using System.ComponentModel;
using Avalonia.Threading;
using TrueFrame.App.ViewModels;
using TrueFrame.Core.Spatial;
using TrueFrame.Core.Diagnostics;
using TrueFrame.Overlay;

namespace TrueFrame.App.Services;

/// <summary>
/// Connects the gallery to SteamVR. Runs entirely on the UI thread. Everything is a SteamVR overlay
/// floating in the room:
/// <list type="bullet">
/// <item>the photo panel, with the list of days beside it and the controls in front of its lower edge,
/// each a panel of its own at a slightly different depth,</item>
/// <item>the viewer, which shows the selected photo a little in front of the photo panel, and the
/// toolbar below it,</item>
/// <item>a round button on the back of the left wrist that shows and hides all of it when it is
/// touched with the other hand.</item>
/// </list>
/// Overlays are composited by SteamVR after the game has rendered, so world lighting and
/// post-processing in VRChat do not affect them.
/// </summary>
internal sealed class VrHost : IDisposable
{
    /// <summary>
    /// The gallery is laid out on a canvas of this many pixels, which is this wide in the room. Each
    /// panel covers a part of the canvas; <see cref="RoomPanel"/> says which and how far in front.
    /// </summary>
    private const float CanvasWidthPixels = 1600;
    private const float CanvasHeightPixels = 1000;
    private const float CanvasWidthMeters = 2.6f;
    private const float MetersPerPixel = CanvasWidthMeters / CanvasWidthPixels;

    /// <summary>A panel of the gallery: where its centre is on the canvas and how far it floats in front.</summary>
    private sealed record RoomPanel(VrPanel Panel, string Key, string Name, float CenterX, float CenterY, float Toward, uint SortOrder)
    {
        public VrOverlay? Overlay { get; set; }

        public float[]? Pose;
    }

    // The wrist button: flat on the back of the left forearm, touched with the right controller.
    private const float WristButtonMeters = 0.16f;
    private const float WristTouchedMeters = 0.24f;

    /// <summary>How close the other hand has to be to the wrist light to use it, and to stop using it.</summary>
    private const float WristTouchMeters = 0.10f;
    private const float WristLeaveMeters = 0.14f;
    private const float WristBehindMeters = 0.14f;
    private const float WristReachMeters = 0.25f;
    private const float WristAboveMeters = 0.03f;

    private const float ToolbarWidthMeters = 1.24f;

    /// <summary>Scale of the panels around the enlarged photo.</summary>
    private const float PanelMetersPerPixel = 0.001f;

    /// <summary>The enlarged photo is shown at its own resolution; this is only what a texture can hold.</summary>
    private const int MaxPhotoPixels = 16384;
    private const float ToolbarGapMeters = 0.04f;

    /// <summary>Used when SteamVR cannot report where the gallery is.</summary>
    /// <summary>
    /// How far the centre of the gallery sits below eye level. Looking slightly down (10 to 20 degrees)
    /// is the relaxed position of the eyes; at the gallery distance this is the lower end of that range.
    /// </summary>
    private const float GalleryAlphaBehindViewer = 0.45f;

    /// <summary>How far in front of the user the gallery is placed.</summary>
    private const float GalleryDistanceMeters = 2.5f;

    /// <summary>How far outside the panels a controller may point and still count as pointing at them.</summary>
    private const float PointingMarginMeters = 0.35f;

    /// <summary>How long the laser stays after the controllers stopped pointing at the panels.</summary>
    private const long LaserHoldMilliseconds = 400;

    private static readonly TimeSpan WaitForSteamVr = TimeSpan.FromMinutes(10);

    /// <summary>About one headset frame, so the laser pointer feels immediate while the gallery is open.</summary>
    private static readonly TimeSpan ActiveInterval = TimeSpan.FromMilliseconds(11);
    private static readonly TimeSpan IdleInterval = TimeSpan.FromMilliseconds(50);

    private readonly GalleryViewModel _viewModel;
    private readonly VrPanel _gallery;
    private readonly VrPanel _toolbar;
    private readonly RoomPanel[] _room;
    private readonly VrPanel _viewerSettings;
    private VrOverlay? _viewerSettingsOverlay;
    private float[]? _viewerSettingsPose;
    private VrOverlay? _dimOverlay;
    private float _dimDarkness = -1;
    private bool _wristVisible;
    private float _wristGaze;
    private float _wristFacing;
    private float _wristTop;
    private float _wristNear;
    private long _nextStateLog;
    private bool _wristTouched;
    private bool _wristReached; // The other hand is on its way to the light.
    private bool _wristArmed;
    private (bool Shown, bool Touched)? _wristLook;
    private readonly Action _exit;
    private readonly FrameClock _timer;
    private readonly long _startedAt = Environment.TickCount64;

    private VrSession? _session;
    private VrOverlay? _wristOverlay;
    private uint? _wristDevice;
    private bool _shown; // Hidden until asked for with the wrist light.
    private long _pointedAtUntil;
    private VrOverlay? _frameOverlay;
    private float[]? _framePose;
    private float[]? _dimPose;
    private (float Width, float Height, float Margin, float Darkness) _frameShape;
    private float _galleryHeight;
    private bool _laserOn;
    private int _galleryInputsSeen;

    /// <summary>
    /// The way each controller's laser leaves it, in the controller's own axes (left, right). SteamVR
    /// does not tell; the laser points well below the axis of the controller's pose (about 38 degrees
    /// on the controllers this was measured with). It starts from that, or from what an earlier
    /// session learned, and is corrected from where the SteamVR laser actually lands, because the
    /// angle differs from one kind of controller to the next.
    /// </summary>
    private readonly float[][] _laserDirection = [[0, -0.61f, -0.79f], [0, -0.61f, -0.79f]];
    private VrOverlay? _viewerOverlay;
    private VrOverlay? _toolbarOverlay;
    private long _nextConnectAttempt;

    private int _textureVersion;
    private PhotoTexture? _pendingTexture;
    private bool _viewerHasTexture;
    private float[]? _galleryPose;
    private float[]? _viewerPose;
    private float[]? _toolbarPose;
    private bool _galleryWasVisible;
    private bool _viewerWasVisible;

    private readonly System.Diagnostics.Stopwatch _perfClock = System.Diagnostics.Stopwatch.StartNew();
    private int _perfTicks;
    private double _perfBusy;
    private double _perfWorst;
    private int _perfUploads;
    private int _perfInputs;
    private double _perfWorstInput;
    private double _perfWorstPresent;
    private int _perfGen2 = GC.CollectionCount(2);
    private int _perfCaptures;
    private TimeSpan _perfGcPause = GC.GetTotalPauseDuration();

    public VrHost(GalleryViewModel viewModel, VrPanel gallery, VrPanel days, VrPanel controls, VrPanel toolbar, VrPanel viewerSettings, Action exit)
    {
        _viewerSettings = viewerSettings;
        if (viewModel.LaserDirections is { Length: 6 } saved)
        {
            for (var hand = 0; hand < 2; hand++)
            {
                float x = (float)saved[hand * 3], y = (float)saved[hand * 3 + 1], z = (float)saved[hand * 3 + 2];
                var length = MathF.Sqrt(x * x + y * y + z * z);
                if (length > 0.5f && z < 0)
                {
                    _laserDirection[hand] = [x / length, y / length, z / length];
                }
            }
        }
        _viewModel = viewModel;
        _gallery = gallery;
        _toolbar = toolbar;

        // Canvas, in pixels: the days in a column on the left, the photos to the right of it, and the
        // controls centred on the lower edge of the photos. Days and controls float in front, like
        // the tab bar and ornaments of a visionOS window.
        _room =
        [
            new RoomPanel(gallery, "trueframe.gallery", "TrueFrame", 962, 476, 0f, 0),
            new RoomPanel(days, "trueframe.days", "TrueFrame Days", 150, 450, 0.04f, 1),
            new RoomPanel(controls, "trueframe.controls", "TrueFrame Controls", 962, 944, 0.07f, 2),
        ];
        _exit = exit;
        _timer = new FrameClock(IdleInterval);
        _timer.Tick += Tick;

        _viewModel.PropertyChanged += OnViewModelChanged;
        _viewModel.RecenterRequested += OnRecenterRequested;
    }

    /// <summary>Forgets where the gallery is, so the next tick puts it in front of the user again.</summary>
    private void OnRecenterRequested() => _galleryPose = null;

    public void Start() => _timer.Start();

    public void Dispose()
    {
        _timer.Stop();
        _timer.Dispose();
        _viewModel.PropertyChanged -= OnViewModelChanged;
        _viewModel.RecenterRequested -= OnRecenterRequested;
        Disconnect();
    }

    private void Tick()
    {
        try
        {
            if (_session is null)
            {
                if (Environment.TickCount64 < _nextConnectAttempt)
                {
                    return;
                }

                _nextConnectAttempt = Environment.TickCount64 + 2000;
                if (!TryConnect())
                {
                    // There is no window to close, so do not linger forever without SteamVR.
                    if (Environment.TickCount64 - _startedAt > WaitForSteamVr.TotalMilliseconds)
                    {
                        _exit();
                    }

                    return;
                }
            }

            if (_session!.PollQuit())
            {
                // TrueFrame lives and dies with SteamVR.
                Disconnect();
                _exit();
                return;
            }

            // In a build that logs: where the time of a slow tick went, part by part.
            var parts = Log.IsDetailed ? new System.Text.StringBuilder() : null;
            var tickBegan = _perfClock.Elapsed.TotalMilliseconds;
            var partBegan = tickBegan;
            void Mark(string name)
            {
                if (parts is not null)
                {
                    var now = _perfClock.Elapsed.TotalMilliseconds;
                    parts.Append(name).Append(' ').Append((now - partBegan).ToString("0")).Append(", ");
                    partBegan = now;
                }
            }

            UpdateWristButton();
            Mark("wrist");

            // The gallery is a group of panels in the room. It is put in front of the user as soon as
            // the headset reports where it is, and again whenever it is shown or the user asks for it.
            if (_shown && _galleryPose is null && _session.GetHeadPose() is { } head)
            {
                _galleryHeight = (float)_viewModel.GalleryHeightMeters;
                _galleryPose = OverlayTransforms.Translated(
                    OverlayTransforms.InFrontOf(head, GalleryDistanceMeters), 0, _galleryHeight, 0);
                PlaceRoom();
            }
            else if (_galleryPose is not null && Math.Abs((float)_viewModel.GalleryHeightMeters - _galleryHeight) > 1e-4f)
            {
                // The height setting moved: slide the gallery up or down where it is.
                var height = (float)_viewModel.GalleryHeightMeters;
                _galleryPose = OverlayTransforms.Translated(_galleryPose, 0, height - _galleryHeight, 0);
                _galleryHeight = height;
                PlaceRoom();
            }

            var galleryVisible = _shown && _galleryPose is not null;
            if (galleryVisible != _galleryWasVisible)
            {
                _galleryWasVisible = galleryVisible;
                _timer.Interval = galleryVisible ? ActiveInterval : IdleInterval;
                foreach (var part in _room)
                {
                    part.Overlay!.SetVisible(galleryVisible);
                    if (galleryVisible)
                    {
                        part.Panel.Invalidate();
                    }
                }
            }

            foreach (var part in _room)
            {
                if (!ReferenceEquals(part.Panel, _gallery))
                {
                    part.Panel.Tick(render: galleryVisible);
                }
            }

            Mark("place and day/control panels");
            var tickStart = _perfClock.Elapsed.TotalMilliseconds;
            var cyclesStart = ThreadCycles();
            _gallery.Tick(render: galleryVisible);
            _perfTickCycles = ThreadCycles() - cyclesStart;
            if (galleryVisible && Log.IsDetailed)
            {
                RecordPerf(_perfClock.Elapsed.TotalMilliseconds - tickStart);
            }

            Mark("photo panel");
            if (_pendingTexture is { } texture)
            {
                _pendingTexture = null;
                _viewerOverlay!.SetPixels(texture);
                _viewerHasTexture = true;
                _viewModel.IsViewerLoading = false;
            }

            var showViewer = galleryVisible && _viewModel.IsViewerOpen && _viewerHasTexture;
            if (showViewer)
            {
                PlaceViewer();
            }

            if (showViewer && !_viewerWasVisible)
            {
                _toolbar.Invalidate();
            }

            _viewerWasVisible = showViewer;
            foreach (var part in _room)
            {
                part.Overlay!.SetAlpha(showViewer ? GalleryAlphaBehindViewer : 1f);
            }

            Mark("enlarged photo");
            UpdateLaser(galleryVisible, showViewer);
            Mark("laser");
            // Around the photo: either a soft frame, or the whole view darkened.
            var dim = showViewer && _viewModel.ViewerDimEverything;
            if (dim)
            {
                var darkness = MathF.Round((float)_viewModel.ViewerFrameDarkness, 2);
                if (darkness != _dimDarkness)
                {
                    _dimDarkness = darkness;
                    _dimOverlay!.SetPixels(PhotoTexture.Shade(darkness));
                }
            }

            _dimOverlay!.SetVisible(dim);
            _frameOverlay!.SetVisible(showViewer && !dim && _frameShape.Margin > 0);
            _viewerOverlay!.SetVisible(showViewer);
            _toolbarOverlay!.SetVisible(showViewer);
            _toolbar.Tick(render: showViewer);
            var showViewerSettings = showViewer && _viewModel.IsViewerSettingsOpen;
            if (showViewerSettings && !_viewerSettingsOverlay!.IsVisible)
            {
                _viewerSettings.Invalidate();
            }

            _viewerSettingsOverlay!.SetVisible(showViewerSettings);
            _viewerSettings.Tick(render: showViewerSettings);
            Mark("photo bar");
            if (Log.IsDetailed && Environment.TickCount64 > _nextStateLog)
            {
                // For diagnosis: what each panel of the gallery has sent and whether SteamVR shows it.
                _nextStateLog = Environment.TickCount64 + 3000;
                LogLaser("panels: " + string.Join("; ", _room.Select(part =>
                    $"{part.Key} visible {part.Overlay!.IsVisible}, sent {part.Panel.Uploads}, changed {part.Panel.Changes}, captured {part.Panel.Captures}")) +
                    $"; shown {_shown}, placed {_galleryPose is not null}; wrist visible {_wristVisible}, gaze {_wristGaze:0.00}, sideways {_wristFacing:0.00}, top {_wristTop:0.00}, near {_wristNear:0.00}, drawn {_wristOverlay?.IsVisible}");
            }
            if (parts is not null && _perfClock.Elapsed.TotalMilliseconds - tickBegan > 100)
            {
                LogLaser($"slow tick in all, {_perfClock.Elapsed.TotalMilliseconds - tickBegan:0} ms: {parts}");
            }
        }
        catch (InvalidOperationException ex)
        {
            // SteamVR rejected a call, usually because it is going away. Reconnect from scratch.
            Log.Error("SteamVR rejected a call; reconnecting", ex);
            Disconnect();
            _nextConnectAttempt = Environment.TickCount64 + 5000;
        }
    }

    private readonly System.Text.StringBuilder _perfScroll = new();
    private readonly double[] _perfPhases = new double[5];
    private long _perfLastStamp;
    private double _perfWorstGap;
    private ulong _perfTickCycles;
    private double _cyclesPerMillisecond;
    private int _perfTickGen2;

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern nint GetCurrentThread();

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool QueryThreadCycleTime(nint thread, out ulong cycles);

    /// <summary>CPU cycles this thread has actually run; waiting and being pushed aside do not count.</summary>
    private static ulong ThreadCycles() => QueryThreadCycleTime(GetCurrentThread(), out var cycles) ? cycles : 0;

    /// <summary>Describes a tick that took long enough to be seen as a pause while scrolling.</summary>
    private string DescribeSlowTick(double tickMilliseconds, double[] phases)
    {
        if (_cyclesPerMillisecond == 0)
        {
            // Calibrate: spin for a few milliseconds and see how many cycles that is.
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var start = ThreadCycles();
            while (watch.Elapsed.TotalMilliseconds < 5)
            {
            }

            _cyclesPerMillisecond = Math.Max(1, (ThreadCycles() - start) / watch.Elapsed.TotalMilliseconds);
        }

        return $"slow tick {tickMilliseconds:0} ms: input {_gallery.LastInputMilliseconds:0.0}, layout {phases[0]:0.0}, render {phases[1]:0.0}, " +
            $"read back {phases[2]:0.0}, compare+copy {phases[3]:0.0}, send {phases[4]:0.0}; " +
            $"CPU actually used {_perfTickCycles / _cyclesPerMillisecond:0} ms, gen2 GCs {GC.CollectionCount(2) - _perfTickGen2}";
    }

    private void RecordPerf(double tickMilliseconds)
    {
        var stamp = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_perfLastStamp != 0)
        {
            _perfWorstGap = Math.Max(_perfWorstGap, System.Diagnostics.Stopwatch.GetElapsedTime(_perfLastStamp, stamp).TotalMilliseconds);
        }

        _perfLastStamp = stamp;
        _perfTicks++;
        _perfBusy += tickMilliseconds;
        _perfWorst = Math.Max(_perfWorst, tickMilliseconds);
        _perfWorstInput = Math.Max(_perfWorstInput, _gallery.LastInputMilliseconds);
        _perfWorstPresent = Math.Max(_perfWorstPresent, _gallery.LastPresentMilliseconds);
        if (_gallery.SlowInput is { } slow)
        {
            _gallery.SlowInput = null;
            Log.Info($"slow input: {slow}");
        }

        var phases = new double[5];
        for (var i = 0; i < phases.Length; i++)
        {
            phases[i] = _gallery.Phases[i] - _perfPhases[i];
            _perfPhases[i] = _gallery.Phases[i];
        }

        if (tickMilliseconds > 45)
        {
            _perfScroll.AppendLine($"  {DateTime.Now:ss.fff} {DescribeSlowTick(tickMilliseconds, phases)}");
        }

        _perfTickGen2 = GC.CollectionCount(2);
        if (_gallery.LastScrollInput != default || _gallery.ScrollPending != default)
        {
            _perfScroll.AppendLine(
                $"  {DateTime.Now:ss.fff} scroll in {_gallery.LastScrollInput.Y:0.0000}, pending {_gallery.ScrollPending.Y:0.00}, " +
                $"laser {_gallery.LastPoint.X:0},{_gallery.LastPoint.Y:0}, {(_gallery.Window as Views.GalleryWindow)?.DescribeScroll()}, tick {tickMilliseconds:0} ms");
        }

        if (_perfClock.Elapsed.TotalSeconds < 2)
        {
            return;
        }

        var seconds = _perfClock.Elapsed.TotalSeconds;
        var uploads = _gallery.Uploads - _perfUploads;
        var inputs = _gallery.Inputs - _perfInputs;
        if (_perfScroll.Length > 0)
        {
            Log.Info("scroll trace:" + Environment.NewLine + _perfScroll.ToString().TrimEnd());
            _perfScroll.Clear();
        }

        Log.Info(
                $"ticks/s {_perfTicks / seconds:0.0}, frames sent/s {uploads / seconds:0.0}, " +
                $"inputs/s {inputs / seconds:0.0}, tick avg {_perfBusy / _perfTicks:0.0} ms, worst {_perfWorst:0.0} ms " +
                $"(input {_perfWorstInput:0.0}, render+send {_perfWorstPresent:0.0}), captures/s {(_gallery.Captures - _perfCaptures) / seconds:0.0}, gen2 GCs {GC.CollectionCount(2) - _perfGen2}, " +
                $"GC pause {(GC.GetTotalPauseDuration() - _perfGcPause).TotalMilliseconds:0} ms, longest gap between ticks {_perfWorstGap:0} ms");
        _perfWorstGap = 0;

        _perfUploads = _gallery.Uploads;
        _perfInputs = _gallery.Inputs;
        _perfTicks = 0;
        _perfBusy = 0;
        _perfWorst = 0;
        _perfWorstInput = 0;
        _perfWorstPresent = 0;
        _perfGen2 = GC.CollectionCount(2);
        _perfCaptures = _gallery.Captures;
        _perfGcPause = GC.GetTotalPauseDuration();
        _perfClock.Restart();
    }

    private bool TryConnect()
    {
        var session = VrSession.TryConnect(out _);
        if (session is null)
        {
            return false;
        }

        try
        {
            foreach (var part in _room)
            {
                part.Overlay = session.CreateOverlay(part.Key, part.Name);
                part.Overlay.SetWidthMeters((float)part.Panel.Window.Width * MetersPerPixel);
                part.Overlay.EnableLaserInput();
                part.Overlay.SetSortOrder(part.SortOrder);
                part.Pose = null;
            }

            _wristOverlay = session.CreateOverlay("trueframe.wrist", "TrueFrame Wrist Button");
            _wristOverlay.CopyPixels = true;
            _wristOverlay.SetWidthMeters(WristButtonMeters);
            _wristOverlay.SetSortOrder(8);
            _wristDevice = null;
            _wristVisible = _wristTouched = _wristArmed = false;
            _wristLook = null;

            // Darkens the whole view around an enlarged photo: a very large sheet right behind the
            // photo. SteamVR draws nearer overlays over farther ones whatever their sort order, so a
            // sheet in front of the eyes would cover the photo as well.
            _dimOverlay = session.CreateOverlay("trueframe.dim", "TrueFrame Dimmer");
            _dimOverlay.CopyPixels = true;
            _dimOverlay.SetWidthMeters(60f);
            _dimOverlay.SetSortOrder(3);
            _dimPose = null;
            _dimDarkness = -1;

            _frameOverlay = session.CreateOverlay("trueframe.frame", "TrueFrame Viewer Frame");
            _frameOverlay.SetSortOrder(3);
            _framePose = null;
            _frameShape = default;

            _viewerOverlay = session.CreateOverlay("trueframe.viewer", "TrueFrame Viewer");
            _viewerOverlay.EnableLaserInput(); // Absorbs the laser so it does not click thumbnails behind the photo.
            _viewerOverlay.SetSortOrder(4);
            _viewerOverlay.Mipmaps = true; // A full-size photo is far larger than it appears in the headset.

            _toolbarOverlay = session.CreateOverlay("trueframe.toolbar", "TrueFrame Viewer Controls");
            _toolbarOverlay.SetWidthMeters(ToolbarWidthMeters);
            _toolbarOverlay.EnableLaserInput();
            _toolbarOverlay.SetSortOrder(5);

            _viewerSettingsOverlay = session.CreateOverlay("trueframe.viewersettings", "TrueFrame Photo Settings");
            _viewerSettingsOverlay.SetWidthMeters((float)_viewerSettings.Window.Width * PanelMetersPerPixel);
            _viewerSettingsOverlay.EnableLaserInput();
            _viewerSettingsOverlay.SetSortOrder(6);
            _viewerSettingsPose = null;
        }
        catch (InvalidOperationException ex)
        {
            Log.Error("Could not create the overlays", ex);
            session.Dispose();
            ForgetOverlays();
            return false;
        }

        _session = session;
        foreach (var part in _room)
        {
            part.Panel.Overlay = part.Overlay;
        }

        _toolbar.Overlay = _toolbarOverlay;
        _viewerSettings.Overlay = _viewerSettingsOverlay;
        _viewerHasTexture = false;
        _galleryPose = null;
        _viewerPose = null;
        _toolbarPose = null;
        _galleryWasVisible = false;
        _viewerWasVisible = false;
        _timer.Interval = IdleInterval;

        RequestViewerTexture();
        return true;
    }

    private void Disconnect()
    {
        ForgetOverlays();
        _pendingTexture = null;
        _viewerHasTexture = false;
        _session?.Dispose();
        _session = null;
    }

    private void ForgetOverlays()
    {
        foreach (var part in _room)
        {
            part.Panel.Overlay = null;
            part.Overlay = null;
            part.Pose = null;
        }

        _toolbar.Overlay = null;
        _viewerSettings.Overlay = null;
        _viewerOverlay = _toolbarOverlay = _wristOverlay = _frameOverlay = _dimOverlay = _viewerSettingsOverlay = null;
    }

    /// <summary>
    /// The light on the left wrist that shows and hides the gallery. It only appears, and only works,
    /// while the wrist is turned up to be looked at, like a watch. To use it, bring the right
    /// controller to it and pull the trigger; touching alone does nothing, so brushing past it or
    /// resting the hands together cannot flip the gallery.
    /// </summary>
    private void UpdateWristButton()
    {
        var session = _session!;
        var wrist = _wristOverlay!;
        var left = session.GetControllerIndex(left: true);
        if (left != _wristDevice)
        {
            _wristDevice = left;
        }

        var visible = false;
        var touched = false;
        var reaching = false;
        uint? hand = null;
        if (left is { } leftDevice && session.GetDevicePose(leftDevice) is { } leftPose && session.GetHeadPose() is { } head)
        {
            // The light shows while the wrist is turned over (the palm towards the eyes, like looking
            // at the inside of the wrist), held up and looked at. It always faces the eyes.
            var (offsetX, offsetY, behind) = ((float)_viewModel.WristOffsetX, (float)_viewModel.WristOffsetY, WristBehindMeters + (float)_viewModel.WristOffsetZ);
            var button = OverlayTransforms.Translated(leftPose, offsetX, offsetY, behind);
            OverlayTransforms.Glance(head, button, leftPose[0], leftPose[4], leftPose[8], out var gaze, out var sideways);
            OverlayTransforms.Glance(head, button, leftPose[1], leftPose[5], leftPose[9], out _, out var top);
            var near = OverlayTransforms.Distance(head, button);

            // Once it is out, it stays until the eyes clearly leave it, so it does not flicker.
            // How far the wrist is turned over: 0 degrees with the top of the controller towards the
            // eyes (held as usual it is within about 45), 90 edge-on. Once the light is out it gets
            // some more room, so it does not flicker at the edge of the range.
            var turned = MathF.Acos(Math.Clamp(top, -1f, 1f)) * (180f / MathF.PI);
            var off = Math.Abs(turned - (float)_viewModel.WristAngleDegrees);
            var room = (float)_viewModel.WristToleranceDegrees + (_wristVisible ? 10f : 0f);
            visible = near < 0.8f && gaze > (_wristVisible ? 0.40f : 0.50f) && off < room;
            wrist.SetAlpha((float)_viewModel.WristBrightness);
            (_wristGaze, _wristFacing, _wristTop, _wristNear) = (gaze, sideways, top, near);
            if (visible)
            {
                wrist.AttachTo(leftDevice, OverlayTransforms.FacingFrom(leftPose, head, offsetX, offsetY, behind, WristAboveMeters));
            }

            if (visible && session.GetControllerIndex(left: false) is { } rightDevice && session.GetDevicePose(rightDevice) is { } rightPose)
            {
                // Where on a controller its pose sits differs between kinds of controller, so any
                // part along its length counts: the closest of a few points from front to grip.
                var distance = float.MaxValue;
                for (var along = -0.08f; along <= 0.121f; along += 0.04f)
                {
                    distance = Math.Min(distance, OverlayTransforms.Distance(button, OverlayTransforms.Translated(rightPose, 0, 0, along)));
                }

                touched = distance < (_wristTouched ? WristLeaveMeters : WristTouchMeters);
                reaching = distance < WristReachMeters;
                hand = rightDevice;
            }
        }

        if (visible != _wristVisible)
        {
            _wristVisible = visible;
            wrist.SetVisible(visible);
        }

        if (touched && !_wristTouched && hand is { } entering)
        {
            session.Pulse(entering);
        }

        _wristTouched = touched;
        _wristReached = reaching;

        // The trigger has to be pulled while on the light: one that was already held does not count.
        var pulled = touched && hand is { } touching && session.IsTriggerPulled(touching);
        var pressed = touched && _wristArmed && pulled;
        _wristArmed = touched && !pulled;

        if (pressed)
        {
            _shown = !_shown;
            if (_shown)
            {
                // Showing the gallery brings it to where the user is looking now.
                _galleryPose = null;
            }

            session.Pulse(hand!.Value);
            LogLaser(_shown ? "wrist: gallery shown" : "wrist: gallery hidden");
        }

        if (visible && _wristLook != (_shown, touched))
        {
            _wristLook = (_shown, touched);
            wrist.SetPixels(PhotoTexture.WristGlow(_shown, touched));
            wrist.SetWidthMeters(touched ? WristTouchedMeters : WristButtonMeters); // Swells under the other hand.
        }
    }

    /// <summary>
    /// Turns the SteamVR laser on while a controller points at the panels and off again when both
    /// point elsewhere. While it is on, SteamVR sends the controllers to the panels instead of the
    /// game; having it on all the time would lock the user out of the game while the gallery is shown.
    /// </summary>
    private void UpdateLaser(bool galleryVisible, bool viewerVisible)
    {
        var now = Environment.TickCount64;
        string? reason = null;
        if (galleryVisible && _galleryPose is { } gallery)
        {
            float[]?[] poses = [null, null];
            for (var hand = 0; hand < 2; hand++)
            {
                if (_session!.GetControllerIndex(left: hand == 0) is not { } device || _session.GetDevicePose(device) is not { } pose)
                {
                    continue;
                }

                poses[hand] = pose;
                var hit = OverlayTransforms.TryPointAt(pose, _laserDirection[hand], gallery, out var x, out var y)
                    && Math.Abs(x) < CanvasWidthMeters / 2 + PointingMarginMeters
                    && Math.Abs(y) < CanvasHeightPixels * MetersPerPixel / 2 + PointingMarginMeters;
                if (!hit && viewerVisible && _viewerPose is { } viewer)
                {
                    // The enlarged photo with its bar below.
                    var below = ToolbarGapMeters + ToolbarWidthMeters / _toolbar.Aspect;
                    hit = OverlayTransforms.TryPointAt(pose, _laserDirection[hand], viewer, out x, out y)
                        && Math.Abs(x) < Math.Max(_viewerOverlay!.WidthMeters, ToolbarWidthMeters) / 2 + PointingMarginMeters
                        && y < _viewerOverlay.HeightMeters / 2 + PointingMarginMeters
                        && y > -_viewerOverlay.HeightMeters / 2 - below - PointingMarginMeters;
                }

                if (hit)
                {
                    reason = hand == 0 ? "left controller points at it" : "right controller points at it";
                }
            }

            // Once the laser is out, SteamVR knows best whether it is on a panel: the estimate above
            // must not take the laser away in the middle of a click or a scroll.
            if (_laserOn && (_room.Any(part => part.Overlay!.IsHovered) || _viewerOverlay!.IsHovered || _toolbarOverlay!.IsHovered || _viewerSettingsOverlay!.IsHovered))
            {
                reason ??= "laser is on a panel";
            }

            if (_wristReached)
            {
                // A hand reaching for the wrist light often points at a panel on the way. The laser
                // would take its trigger, so it goes away at once.
                reason = null;
                _pointedAtUntil = 0;
            }
            else if (reason is not null)
            {
                _pointedAtUntil = now + LaserHoldMilliseconds;
            }

            CalibrateLaser(poses);
        }
        else
        {
            _pointedAtUntil = 0;
        }

        var on = now < _pointedAtUntil;
        if (on != _laserOn)
        {
            _laserOn = on;
            _room[0].Overlay!.SetInteractive(on);
            LogLaser(on ? $"laser on: {reason}" : "laser off");
            if (!on)
            {
                _viewModel.RememberLaserDirections([.. _laserDirection.SelectMany(d => d.Select(v => Math.Round((double)v, 3)))]);
            }
        }
    }

    /// <summary>
    /// Learns the direction of a controller's laser from a spot where the SteamVR laser has just landed
    /// on the photo panel, so that pointing at the panels is recognised where the user really aims.
    /// </summary>
    private void CalibrateLaser(float[]?[] poses)
    {
        var inputs = _gallery.Inputs;
        if (inputs == _galleryInputsSeen || _room[0].Pose is not { } panel || !_room[0].Overlay!.IsHovered)
        {
            _galleryInputsSeen = inputs;
            return;
        }

        _galleryInputsSeen = inputs;
        var window = _gallery.Window;
        var spot = OverlayTransforms.Translated(
            panel,
            (float)(_gallery.LastPoint.X - window.Width / 2) * MetersPerPixel,
            (float)(window.Height / 2 - _gallery.LastPoint.Y) * MetersPerPixel,
            0);

        // The laser belongs to the controller whose known direction fits the spot best. It only
        // counts when it fits well (within about 25 degrees) and clearly better than the other hand:
        // taking the other hand's laser for this one would teach it a direction that is far off.
        var best = -1;
        var bestFit = 0.90f;
        var otherFit = -1f;
        float[]? bestDirection = null;
        for (var hand = 0; hand < 2; hand++)
        {
            if (poses[hand] is not { } pose)
            {
                continue;
            }

            var direction = OverlayTransforms.DirectionTo(pose, spot);
            var known = _laserDirection[hand];
            var fit = direction[0] * known[0] + direction[1] * known[1] + direction[2] * known[2];
            if (fit > bestFit)
            {
                otherFit = best < 0 ? otherFit : bestFit;
                (best, bestFit, bestDirection) = (hand, fit, direction);
            }
            else
            {
                otherFit = Math.Max(otherFit, fit);
            }
        }

        if (best < 0 || otherFit > bestFit - 0.02f)
        {
            return;
        }

        var learned = _laserDirection[best];
        float x = learned[0] * 0.9f + bestDirection![0] * 0.1f, y = learned[1] * 0.9f + bestDirection[1] * 0.1f, z = learned[2] * 0.9f + bestDirection[2] * 0.1f;
        var length = MathF.Sqrt(x * x + y * y + z * z);
        _laserDirection[best] = [x / length, y / length, z / length];
    }

    private void LogLaser(string message)
    {
        if (Log.IsDetailed)
        {
            var directions = string.Join(" / ", _laserDirection.Select(d => $"{d[0]:0.00} {d[1]:0.00} {d[2]:0.00}"));
            Log.Info($"{message} (laser directions left / right: {directions})");
        }
    }

    /// <summary>Puts the viewer in front of the gallery (toward the user) and the toolbar right below it.</summary>
    private void PlaceViewer()
    {
        var viewer = _viewerOverlay!;
        // The photo keeps a height of its own, apart from the gallery's.
        var basePose = _galleryPose is null
            ? null
            : OverlayTransforms.Translated(_galleryPose, 0, (float)_viewModel.ViewerHeightMeters - _galleryHeight, 0);
        if (basePose is null)
        {
            return;
        }

        // The size setting is the longest edge, so portrait photos get a narrower panel.
        var size = (float)_viewModel.ViewerSizeMeters;
        var aspect = viewer.Aspect;
        viewer.SetWidthMeters(aspect >= 1f ? size : size * aspect);

        // The bar below the photo stays where it is from photo to photo, and the photo stands on it:
        // its lower edge is where that of a 16:9 photo centered at the set height would be, and
        // taller photos reach further up.
        var floor = -size * 9f / 32f;
        var lift = floor + viewer.HeightMeters / 2;
        var photoPose = OverlayTransforms.Translated(basePose, 0, lift, 0);

        var distance = (float)_viewModel.ViewerDistanceMeters;
        Place(viewer, ref _viewerPose, OverlayTransforms.Translated(photoPose, 0, 0, distance));

        // The soft frame: a little behind the photo and larger by the margin on every side.
        var shape = (viewer.WidthMeters, viewer.HeightMeters, MathF.Round((float)_viewModel.ViewerFrameMeters, 2), MathF.Round((float)_viewModel.ViewerFrameDarkness, 2));
        if (shape != _frameShape)
        {
            _frameShape = shape;
            if (shape.Item3 > 0)
            {
                _frameOverlay!.SetPixels(PhotoTexture.SoftFrame(shape.Item1, shape.Item2, shape.Item3, shape.Item4, out var usedWidth, out var usedHeight));
                _frameOverlay.ShowTexturePart(usedWidth, usedHeight);
                _frameOverlay.SetWidthMeters(shape.Item1 + shape.Item3 * 2);
                LogLaser($"frame texture written: margin {shape.Item3:0.00} m, darkness {shape.Item4:0.00}");
            }
        }

        // Both stay in front of the gallery's own panels, the nearest of which floats 0.07 m in front.
        Place(_frameOverlay!, ref _framePose, OverlayTransforms.Translated(photoPose, 0, 0, distance - 0.02f));
        Place(_dimOverlay!, ref _dimPose, OverlayTransforms.Translated(photoPose, 0, 0, distance - 0.03f));

        var toolbarHeight = ToolbarWidthMeters / _toolbar.Aspect;
        var drop = -floor + ToolbarGapMeters + toolbarHeight / 2;
        Place(_toolbarOverlay!, ref _toolbarPose, OverlayTransforms.Translated(basePose, 0, -drop, distance + 0.02f));

        // The photo's settings: above the right end of the bar, over the lower right corner of the photo.
        var settingsWidth = (float)_viewerSettings.Window.Width * PanelMetersPerPixel;
        var settingsHeight = settingsWidth / _viewerSettings.Aspect;
        Place(
            _viewerSettingsOverlay!,
            ref _viewerSettingsPose,
            OverlayTransforms.Translated(
                basePose,
                ToolbarWidthMeters / 2 - settingsWidth / 2,
                -drop + toolbarHeight / 2 + ToolbarGapMeters + settingsHeight / 2,
                distance + 0.06f));
    }

    /// <summary>Puts the panels of the gallery at their places around <see cref="_galleryPose"/>.</summary>
    private void PlaceRoom()
    {
        foreach (var part in _room)
        {
            var right = (part.CenterX - CanvasWidthPixels / 2) * MetersPerPixel;
            var up = (CanvasHeightPixels / 2 - part.CenterY) * MetersPerPixel;
            Place(part.Overlay!, ref part.Pose, OverlayTransforms.Translated(_galleryPose!, right, up, part.Toward));
        }
    }

    /// <summary>Only talks to SteamVR when the pose actually changed.</summary>
    private static void Place(VrOverlay overlay, ref float[]? current, float[] pose)
    {
        if (current is not null && current.AsSpan().SequenceEqual(pose))
        {
            return;
        }

        current = pose;
        overlay.SetTransform(pose);
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(GalleryViewModel.SelectedPhoto))
        {
            RequestViewerTexture();
        }
    }

    /// <summary>
    /// Decodes the selected photo off the UI thread. The previous photo stays on the viewer until the
    /// new one is ready, so stepping through photos does not flicker.
    /// </summary>
    private void RequestViewerTexture()
    {
        var version = ++_textureVersion;
        var photo = _viewModel.SelectedPhoto;
        if (photo is null)
        {
            _pendingTexture = null;
            _viewerHasTexture = false;
            _viewModel.IsViewerLoading = false;
            return;
        }

        if (_session is null)
        {
            return;
        }

        // Reading a full-size photo takes a moment. The bar shows that it is on its way; with no
        // photo up yet, a stand-in of the same shape opens at once.
        _viewModel.IsViewerLoading = true;
        if (!_viewerHasTexture)
        {
            var aspect = photo.Info.Width is int w && w > 0 && photo.Info.Height is int h && h > 0 ? (float)w / h : 16f / 9f;
            _viewerOverlay!.SetPixels(PhotoTexture.Placeholder("Loading…", 1024, Math.Clamp((int)(1024 / aspect), 64, 4096)));
            _viewerHasTexture = true;
        }

        var path = photo.Info.Path;
        Log.Info($"Opening {Log.Path(path)}, {photo.Info.Width}x{photo.Info.Height}, world {Log.Name(photo.Info.World)}");
        var maxSize = MaxPhotoPixels;
        _ = Task.Run(() => PhotoTexture.Load(path, maxSize) ?? PhotoTexture.Placeholder("This photo could not be loaded"))
            .ContinueWith(
                task =>
                {
                    if (version == _textureVersion && task.IsCompletedSuccessfully)
                    {
                        _pendingTexture = task.Result;
                    }
                },
                CancellationToken.None,
                TaskContinuationOptions.None,
                TaskScheduler.FromCurrentSynchronizationContext());
    }
}
