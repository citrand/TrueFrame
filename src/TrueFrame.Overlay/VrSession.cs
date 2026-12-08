using System.Diagnostics;
using System.Runtime.InteropServices;
using Valve.VR;

namespace TrueFrame.Overlay;

/// <summary>
/// What a controller reports: whether its trigger is pulled, its thumbstick from -1 to 1, and how far
/// the trigger is pulled from 0 to 1.
/// </summary>
public readonly record struct ControllerInput(bool Trigger, float StickX, float StickY, float Pull = 0);

/// <summary>
/// A connection to SteamVR as an overlay application. All members, and all <see cref="VrOverlay"/>
/// objects created from it, must be used from a single thread.
/// </summary>
public sealed class VrSession : IDisposable
{
    private static readonly uint EventSize = (uint)Marshal.SizeOf<VREvent_t>();

    private readonly CVRSystem _system;
    private readonly CVROverlay _overlay;
    private readonly GpuDevice? _gpu;
    private readonly List<VrOverlay> _overlays = [];
    private readonly TrackedDevicePose_t[] _poses = new TrackedDevicePose_t[OpenVR.k_unMaxTrackedDeviceCount];
    private bool _disposed;

    private VrSession(CVRSystem system, CVROverlay overlay)
    {
        _system = system;
        _overlay = overlay;

        // Without a Direct3D device the overlays still work through SetOverlayRaw, they only flicker more.
        _gpu = GpuDevice.TryCreate(system);
    }

    public static bool IsSteamVrRunning()
    {
        var processes = Process.GetProcessesByName("vrserver");
        try
        {
            return processes.Length > 0;
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
    }

    /// <summary>
    /// Connects to a running SteamVR. Returns null and an explanation when that is not possible.
    /// Never launches SteamVR.
    /// </summary>
    public static VrSession? TryConnect(out string? error)
    {
        error = null;

        // Initializing as an overlay application would launch SteamVR, so only connect when it is already up.
        if (!IsSteamVrRunning())
        {
            error = "SteamVR is not running.";
            return null;
        }

        OpenVrNativeLibrary.EnsureRegistered();
        if (OpenVrNativeLibrary.FindLibraryPath() is null)
        {
            error = "openvr_api.dll was not found. Is SteamVR installed?";
            return null;
        }

        var initError = EVRInitError.None;
        var system = OpenVR.Init(ref initError, EVRApplicationType.VRApplication_Overlay);
        if (initError != EVRInitError.None || system is null)
        {
            error = $"Could not connect to SteamVR: {OpenVR.GetStringForHmdError(initError)}";
            return null;
        }

        var overlay = OpenVR.Overlay;
        if (overlay is null)
        {
            OpenVR.Shutdown();
            error = "SteamVR did not provide the overlay interface.";
            return null;
        }

        return new VrSession(system, overlay);
    }

    /// <summary>Creates a free-floating overlay. It stays hidden until <see cref="VrOverlay.SetVisible"/> is called.</summary>
    public VrOverlay CreateOverlay(string key, string name)
    {
        ulong handle = 0;
        Check(_overlay, _overlay.CreateOverlay(key, name, ref handle), "create an overlay");

        var result = new VrOverlay(_overlay, _gpu, handle);
        _overlays.Add(result);
        return result;
    }

    /// <summary>Pumps SteamVR's event queue. Returns true when SteamVR is shutting down.</summary>
    public bool PollQuit()
    {
        var vrEvent = default(VREvent_t);
        while (_system.PollNextEvent(ref vrEvent, EventSize))
        {
            if (vrEvent.eventType == (uint)EVREventType.VREvent_Quit)
            {
                _system.AcknowledgeQuit_Exiting();
                return true;
            }
        }

        return false;
    }

    /// <summary>Row-major 3x4 pose of the headset in the standing tracking space, or null while it is not tracked.</summary>
    public float[]? GetHeadPose()
    {
        _system.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseStanding, 0, _poses);
        var hmd = _poses[OpenVR.k_unTrackedDeviceIndex_Hmd];
        return hmd.bPoseIsValid ? ToArray(hmd.mDeviceToAbsoluteTracking) : null;
    }

    /// <summary>Device index of the left or right hand controller, or null while there is none.</summary>
    public uint? GetControllerIndex(bool left)
    {
        var index = _system.GetTrackedDeviceIndexForControllerRole(
            left ? ETrackedControllerRole.LeftHand : ETrackedControllerRole.RightHand);
        return index < OpenVR.k_unMaxTrackedDeviceCount ? index : null;
    }

    /// <summary>Row-major 3x4 pose of a tracked device in the standing tracking space, or null while it is not tracked.</summary>
    public float[]? GetDevicePose(uint deviceIndex)
    {
        _system.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseStanding, 0, _poses);
        var pose = _poses[deviceIndex];
        return pose.bPoseIsValid ? ToArray(pose.mDeviceToAbsoluteTracking) : null;
    }

    /// <summary>Whether the trigger of a controller is pulled.</summary>
    public bool IsTriggerPulled(uint deviceIndex) => GetControllerInput(deviceIndex) is { Trigger: true };

    private const float TriggerPulledAt = 0.7f;

    private static readonly uint ActiveSetSize = (uint)Marshal.SizeOf<VRActiveActionSet_t>();
    private static readonly uint AnalogDataSize = (uint)Marshal.SizeOf<InputAnalogActionData_t>();

    private CVRInput? _input;
    private ulong _mainSet;
    private ulong _triggerSet;
    private ulong _stickSet;
    private ulong _pullAction;
    private ulong _scrollAction;
    private ulong _heldPullAction;
    private ulong _heldScrollAction;
    private ulong _hapticAction;
    private readonly ulong[] _handSources = new ulong[2];

    // One array per number of active sets, so that a tick allocates nothing.
    private readonly VRActiveActionSet_t[][] _activeSets = [.. Enumerable.Range(1, 5).Select(count => new VRActiveActionSet_t[count])];

    /// <summary>
    /// Reads the controllers through SteamVR Input from now on, with the actions of the manifest at
    /// <paramref name="manifestPath"/>. That is what makes <see cref="CaptureInput"/> possible. Returns
    /// false and an explanation when SteamVR does not take the manifest; the controllers are then
    /// read the old way, which cannot keep anything from the game.
    /// </summary>
    public bool UseActions(string manifestPath, out string? error)
    {
        error = null;
        var input = OpenVR.Input;
        if (input is null)
        {
            error = "SteamVR did not provide the input interface.";
            return false;
        }

        var result = input.SetActionManifestPath(manifestPath);
        if (result == EVRInputError.None) result = input.GetActionSetHandle("/actions/main", ref _mainSet);
        if (result == EVRInputError.None) result = input.GetActionSetHandle("/actions/trigger", ref _triggerSet);
        if (result == EVRInputError.None) result = input.GetActionSetHandle("/actions/stick", ref _stickSet);
        if (result == EVRInputError.None) result = input.GetActionHandle("/actions/main/in/pull", ref _pullAction);
        if (result == EVRInputError.None) result = input.GetActionHandle("/actions/main/in/scroll", ref _scrollAction);
        if (result == EVRInputError.None) result = input.GetActionHandle("/actions/trigger/in/pull", ref _heldPullAction);
        if (result == EVRInputError.None) result = input.GetActionHandle("/actions/stick/in/scroll", ref _heldScrollAction);
        if (result == EVRInputError.None) result = input.GetActionHandle("/actions/main/out/haptic", ref _hapticAction);
        if (result == EVRInputError.None) result = input.GetInputSourceHandle("/user/hand/left", ref _handSources[0]);
        if (result == EVRInputError.None) result = input.GetInputSourceHandle("/user/hand/right", ref _handSources[1]);
        if (result != EVRInputError.None)
        {
            error = $"SteamVR did not take the input actions ({result}).";
            return false;
        }

        _input = input;
        return true;
    }

    /// <summary>
    /// Says what TrueFrame keeps from the game for the tick that follows: the trigger and the
    /// thumbstick of either hand, each on its own. Call once per tick, also with nothing to keep,
    /// since the choice holds until the next call.
    /// </summary>
    /// <remarks>
    /// The trigger and the thumbstick are bound twice. An action set that is always on reads them
    /// next to the game. Two more sets, one for each of them, are switched on for one hand at a time
    /// with a priority from the range SteamVR keeps for overlays: what is bound in such a set is
    /// withheld from every set below it, those of the game and the always-on one alike. Everything
    /// else on the controller stays with the game.
    /// </remarks>
    public void CaptureInput(bool leftTrigger, bool leftStick, bool rightTrigger, bool rightStick)
    {
        if (_input is null)
        {
            return;
        }

        Span<bool> wanted = [leftTrigger, leftStick, rightTrigger, rightStick];
        var count = 1;
        foreach (var want in wanted)
        {
            count += want ? 1 : 0;
        }

        var sets = _activeSets[count - 1];
        sets[0] = new VRActiveActionSet_t { ulActionSet = _mainSet };
        var next = 1;
        for (var i = 0; i < wanted.Length; i++)
        {
            if (wanted[i])
            {
                sets[next++] = new VRActiveActionSet_t
                {
                    ulActionSet = i % 2 == 0 ? _triggerSet : _stickSet,
                    ulRestrictedToDevice = _handSources[i / 2],
                    nPriority = OpenVR.k_nActionSetOverlayGlobalPriorityMin,
                };
            }
        }

        _input.UpdateActionState(sets, ActiveSetSize);
    }

    private bool ReadAnalog(ulong action, int hand, out float x, out float y)
    {
        var data = default(InputAnalogActionData_t);
        var active = _input!.GetAnalogActionData(action, ref data, AnalogDataSize, _handSources[hand]) == EVRInputError.None && data.bActive;
        (x, y) = active ? (data.x, data.y) : (0f, 0f);
        return active;
    }

    /// <summary>
    /// The trigger and thumbstick of a hand through SteamVR Input: from the always-on set, or from the
    /// set that keeps them from the game while that one is on. Null when the controller has no
    /// binding for the trigger.
    /// </summary>
    private ControllerInput? ReadActions(int hand)
    {
        var shared = ReadAnalog(_pullAction, hand, out var pull, out _);
        var held = ReadAnalog(_heldPullAction, hand, out var heldPull, out _);
        if (!shared && !held)
        {
            return null;
        }

        pull = Math.Max(pull, heldPull);
        ReadAnalog(_scrollAction, hand, out var x, out var y);
        if (ReadAnalog(_heldScrollAction, hand, out var heldX, out var heldY))
        {
            (x, y) = (heldX, heldY);
        }

        return new ControllerInput(pull > TriggerPulledAt, x, y, pull);
    }

    private readonly Dictionary<uint, int[]> _axisTypes = [];

    /// <summary>
    /// The trigger and the thumbstick of a controller. They come from SteamVR Input, which is what
    /// lets <see cref="CaptureInput"/> keep them from the game. Without it, and for a controller
    /// without a binding, they are read the old way; controllers without a thumbstick then report
    /// their trackpad while it is touched. Null while the controller does not answer.
    /// </summary>
    public ControllerInput? GetControllerInput(uint deviceIndex)
    {
        if (_input is not null)
        {
            for (var hand = 0; hand < 2; hand++)
            {
                if (GetControllerIndex(left: hand == 0) == deviceIndex && ReadActions(hand) is { } read)
                {
                    return read;
                }
            }
        }

        var state = default(VRControllerState_t);
        if (!_system.GetControllerState(deviceIndex, ref state, (uint)Marshal.SizeOf<VRControllerState_t>()))
        {
            return null;
        }

        var trigger = (state.ulButtonPressed & (1UL << (int)EVRButtonId.k_EButton_SteamVR_Trigger)) != 0 || state.rAxis1.x > TriggerPulledAt;

        // Which of the five axes is the thumbstick differs from one kind of controller to the next.
        if (!_axisTypes.TryGetValue(deviceIndex, out var types))
        {
            types = new int[5];
            var known = false;
            for (var axis = 0; axis < types.Length; axis++)
            {
                var error = ETrackedPropertyError.TrackedProp_Success;
                types[axis] = _system.GetInt32TrackedDeviceProperty(
                    deviceIndex, ETrackedDeviceProperty.Prop_Axis0Type_Int32 + axis, ref error);
                known |= error == ETrackedPropertyError.TrackedProp_Success && types[axis] != 0;
            }

            // A controller that has only just been switched on may not say yet: ask again next time.
            if (known)
            {
                _axisTypes[deviceIndex] = types;
            }
        }

        ReadOnlySpan<VRControllerAxis_t> axes = [state.rAxis0, state.rAxis1, state.rAxis2, state.rAxis3, state.rAxis4];
        float stickX = 0, stickY = 0;
        var hasStick = false;
        for (var axis = 0; axis < types.Length; axis++)
        {
            if (types[axis] == (int)EVRControllerAxisType.k_eControllerAxis_Joystick)
            {
                hasStick = true;
                if (Math.Abs(axes[axis].x) + Math.Abs(axes[axis].y) > Math.Abs(stickX) + Math.Abs(stickY))
                {
                    (stickX, stickY) = (axes[axis].x, axes[axis].y);
                }
            }
        }

        if (!hasStick)
        {
            for (var axis = 0; axis < types.Length; axis++)
            {
                var touched = (state.ulButtonTouched & (1UL << ((int)EVRButtonId.k_EButton_Axis0 + axis))) != 0;
                if (types[axis] == (int)EVRControllerAxisType.k_eControllerAxis_TrackPad && touched)
                {
                    (stickX, stickY) = (axes[axis].x, axes[axis].y);
                    break;
                }
            }
        }

        return new ControllerInput(trigger, stickX, stickY, trigger ? Math.Max(state.rAxis1.x, 1f) : state.rAxis1.x);
    }

    /// <summary>A short buzz on a controller, as feedback for a touch.</summary>
    public void Pulse(uint deviceIndex)
    {
        if (_input is not null)
        {
            for (var hand = 0; hand < 2; hand++)
            {
                if (GetControllerIndex(left: hand == 0) == deviceIndex
                    && _input.TriggerHapticVibrationAction(_hapticAction, 0, 0.02f, 160f, 0.6f, _handSources[hand]) == EVRInputError.None)
                {
                    return;
                }
            }
        }

        _system.TriggerHapticPulse(deviceIndex, 0, 3000);
    }

    /// <summary>
    /// Registers (or removes) the application manifest without showing any overlay. For the
    /// <c>--register</c> and <c>--unregister</c> command-line switches; SteamVR must be running.
    /// </summary>
    public static bool Register(string appKey, string manifestPath, bool register, out string? error)
    {
        error = null;
        if (!IsSteamVrRunning())
        {
            error = "SteamVR is not running.";
            return false;
        }

        OpenVrNativeLibrary.EnsureRegistered();
        var initError = EVRInitError.None;
        OpenVR.Init(ref initError, EVRApplicationType.VRApplication_Utility);
        if (initError != EVRInitError.None)
        {
            error = $"Could not connect to SteamVR: {OpenVR.GetStringForHmdError(initError)}";
            return false;
        }

        try
        {
            if (register)
            {
                if (!SetAutoLaunch(appKey, manifestPath, enabled: true))
                {
                    error = "SteamVR did not accept the application manifest.";
                    return false;
                }

                return true;
            }

            if (OpenVR.Applications?.IsApplicationInstalled(appKey) == false)
            {
                return true; // Not registered: nothing to remove.
            }

            var result = OpenVR.Applications?.RemoveApplicationManifest(manifestPath) ?? EVRApplicationError.None;
            if (result != EVRApplicationError.None)
            {
                error = $"SteamVR could not remove the application manifest ({result}).";
                return false;
            }

            return true;
        }
        finally
        {
            OpenVR.Shutdown();
        }
    }

    /// <summary>Registers the application manifest with SteamVR and turns auto-launch on or off.</summary>
    private static bool SetAutoLaunch(string appKey, string manifestPath, bool enabled)
    {
        var applications = OpenVR.Applications;
        if (applications is null)
        {
            return false;
        }

        if (enabled || applications.IsApplicationInstalled(appKey))
        {
            if (enabled && applications.AddApplicationManifest(manifestPath, false) != EVRApplicationError.None)
            {
                return false;
            }

            return applications.SetApplicationAutoLaunch(appKey, enabled) == EVRApplicationError.None;
        }

        return true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            foreach (var overlay in _overlays)
            {
                _overlay.DestroyOverlay(overlay.Handle);
                overlay.ReleaseTexture();
            }

            _gpu?.Dispose();

            OpenVR.Shutdown();
        }
        catch (Exception)
        {
            // SteamVR may already be gone; there is nothing left to clean up.
        }
    }

    internal static void Check(CVROverlay api, EVROverlayError error, string action)
    {
        if (error != EVROverlayError.None)
        {
            throw new InvalidOperationException($"SteamVR refused to {action} ({api.GetOverlayErrorNameFromEnum(error)}).");
        }
    }

    internal static float[] ToArray(HmdMatrix34_t m) =>
        [m.m0, m.m1, m.m2, m.m3, m.m4, m.m5, m.m6, m.m7, m.m8, m.m9, m.m10, m.m11];

    internal static HmdMatrix34_t ToMatrix(ReadOnlySpan<float> v) => new()
    {
        m0 = v[0], m1 = v[1], m2 = v[2], m3 = v[3],
        m4 = v[4], m5 = v[5], m6 = v[6], m7 = v[7],
        m8 = v[8], m9 = v[9], m10 = v[10], m11 = v[11],
    };
}
