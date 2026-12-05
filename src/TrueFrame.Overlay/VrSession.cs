using System.Diagnostics;
using System.Runtime.InteropServices;
using Valve.VR;

namespace TrueFrame.Overlay;

/// <summary>What a controller reports: whether its trigger is pulled, and its thumbstick from -1 to 1.</summary>
public readonly record struct ControllerInput(bool Trigger, float StickX, float StickY);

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
    public bool IsTriggerPulled(uint deviceIndex)
    {
        var state = default(VRControllerState_t);
        if (!_system.GetControllerState(deviceIndex, ref state, (uint)System.Runtime.InteropServices.Marshal.SizeOf<VRControllerState_t>()))
        {
            return false;
        }

        return (state.ulButtonPressed & (1UL << (int)EVRButtonId.k_EButton_SteamVR_Trigger)) != 0 || state.rAxis1.x > 0.7f;
    }

    private readonly Dictionary<uint, int[]> _axisTypes = [];

    /// <summary>
    /// The trigger and the thumbstick of a controller, read without taking them away from the game.
    /// Controllers without a thumbstick report their trackpad while it is touched. Null while the
    /// controller does not answer.
    /// </summary>
    public ControllerInput? GetControllerInput(uint deviceIndex)
    {
        var state = default(VRControllerState_t);
        if (!_system.GetControllerState(deviceIndex, ref state, (uint)Marshal.SizeOf<VRControllerState_t>()))
        {
            return null;
        }

        var trigger = (state.ulButtonPressed & (1UL << (int)EVRButtonId.k_EButton_SteamVR_Trigger)) != 0 || state.rAxis1.x > 0.7f;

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

        return new ControllerInput(trigger, stickX, stickY);
    }

    /// <summary>A short buzz on a controller, as feedback for a touch.</summary>
    public void Pulse(uint deviceIndex) => _system.TriggerHapticPulse(deviceIndex, 0, 3000);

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
