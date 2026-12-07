using System.Runtime;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Platform;
using Avalonia.Threading;
using TrueFrame.App.Services;
using TrueFrame.App.ViewModels;
using TrueFrame.App.Views;
using TrueFrame.Core.Control;
using TrueFrame.Core.Diagnostics;
using TrueFrame.Core.Settings;
using TrueFrame.Overlay;

namespace TrueFrame.App;

/// <summary>
/// TrueFrame has no desktop window. Avalonia runs on its headless platform and every frame it renders
/// is shown inside VR on a SteamVR overlay; the SteamVR laser pointer is fed back in as mouse input.
/// </summary>
internal static class Program
{
    // What the log holds is decided when building (see build.cmd): errors only, everything, or
    // everything with the names of files and folders masked.
#if LOG_FULL
    private const LogDetail Detail = LogDetail.Full;
#elif LOG_MASKED
    private const LogDetail Detail = LogDetail.Masked;
#else
    private const LogDetail Detail = LogDetail.Minimal;
#endif

    [STAThread]
    public static int Main(string[] args)
    {
        Log.Open(Path.Combine(Path.GetDirectoryName(SettingsStore.DefaultPath)!, "TrueFrame.log"), Detail);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Unhandled exception", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => Log.Error("Unobserved task exception", e.Exception);

        // "--register" adds TrueFrame to SteamVR and starts it together with SteamVR from then on;
        // "--unregister" removes it again. SteamVR has to be running for both.
        if (args.Contains("--register") || args.Contains("--unregister"))
        {
            var register = args.Contains("--register");
            var ok = VrSession.Register(SteamVrManifest.AppKey, SteamVrManifest.Write(), register, out var error);
            var result = ok ? (register ? "Registered with SteamVR." : "Removed from SteamVR.") : error;
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "register.log"), result);
            if (ok)
            {
                Log.Info(result!);
            }
            else
            {
                Log.Error($"Could not {(register ? "register with" : "remove from")} SteamVR: {result}");
            }

            return ok ? 0 : 1;
        }

        // Snapshots do not touch SteamVR, so they may run next to a live instance.
        var snapshotIndex = Array.IndexOf(args, "--snapshot");
        var snapshotFolder = snapshotIndex >= 0 && snapshotIndex + 1 < args.Length ? args[snapshotIndex + 1] : null;

        using var instance = new Mutex(initiallyOwned: true, @"Local\TrueFrame.SingleInstance", out var isFirst);
        if (!isFirst && snapshotFolder is null)
        {
            return 0;
        }

        BuildAvaloniaApp().SetupWithoutStarting();
        AvaloniaSynchronizationContext.InstallIfNeeded();

        using var exit = new CancellationTokenSource();
        using var viewModel = new GalleryViewModel();
        var galleryWindow = new GalleryWindow { DataContext = viewModel };
        var gallery = new VrPanel(galleryWindow);
        gallery.Advancing += galleryWindow.Advance;
        var dayListWindow = new DayListWindow { DataContext = viewModel };
        var days = new VrPanel(dayListWindow);
        days.Advancing += dayListWindow.Advance;
        var controls = new VrPanel(new ControlsWindow { DataContext = viewModel });
        var toolbar = new VrPanel(new ViewerToolbarWindow { DataContext = viewModel });
        var viewerSettings = new VrPanel(new ViewerSettingsWindow { DataContext = viewModel });

        // The glass of the panels follows its brightness setting; every panel uses this one brush.
        // Darker glass is also made denser, since thin dark glass would not carry the text.
        void ApplyGlass()
        {
            if (Application.Current!.Resources["GlassBrush"] is Avalonia.Media.SolidColorBrush glass)
            {
                var brightness = Math.Clamp(viewModel.GalleryGlassBrightness, 0, 1);
                var level = (byte)Math.Round(brightness * 255);
                var alpha = (byte)Math.Round((0.50 - 0.31 * brightness) * 255);
                glass.Color = Avalonia.Media.Color.FromArgb(alpha, level, level, level);
            }
        }

        ApplyGlass();
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(GalleryViewModel.GalleryGlassBrightness))
            {
                ApplyGlass();
            }
        };

        VrHost? host = null;
        ControlServer? control = null;
        if (snapshotFolder is not null)
        {
            // Development aid: render the panels to PNG files without SteamVR, then exit.
            Snapshot.Run(snapshotFolder, viewModel, gallery, days, controls, toolbar, viewerSettings, exit.Cancel);
        }
        else
        {
            Log.Info($"TrueFrame {typeof(Program).Assembly.GetName().Version} started, log: {Detail}");
            host = new VrHost(viewModel, gallery, days, controls, toolbar, viewerSettings, exit.Cancel);
            host.Start();
            control = StartControl(host, viewModel.ControlPort);

            // Without the light only another program brings the gallery up, so the light goes only
            // when one can: not when the port is turned off or taken.
            host.WristLight = viewModel.WristLight || control is null;
            if (!viewModel.WristLight)
            {
                Log.Info(host.WristLight
                    ? "The wrist light stays although the settings turn it off: no port is listening for other programs"
                    : "The wrist light is turned off in the settings");
            }
        }

        viewModel.Start();

        // Every frame allocates large buffers; a blocking full collection would be a visible hitch.
        GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;

        // Windows timers tick every 15.6 ms by default, which would cap the update loop near 50 Hz.
        TimeBeginPeriod(1);
        try
        {
            Dispatcher.UIThread.MainLoop(exit.Token);
        }
        finally
        {
            TimeEndPeriod(1);
            control?.Dispose();
            host?.Dispose();
            Log.Info("TrueFrame stopped");
        }

        return 0;
    }

    /// <summary>Lets other programs on this computer show and hide the gallery; see <see cref="ControlServer"/>.</summary>
    private static ControlServer? StartControl(VrHost host, int port)
    {
        if (port <= 0)
        {
            return null;
        }

        var version = typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "";
        try
        {
            // The gallery belongs to the UI thread; a request waits there for its turn.
            return new ControlServer(port, request => Dispatcher.UIThread.Invoke(() =>
            {
                switch (request)
                {
                    case GalleryRequest.Show:
                        host.ShowGallery(true);
                        break;
                    case GalleryRequest.Hide:
                        host.ShowGallery(false);
                        break;
                    case GalleryRequest.Toggle:
                        host.ShowGallery(!host.IsGalleryShown);
                        break;
                }

                return new ControlState(version, host.IsConnected, host.IsGalleryShown);
            }));
        }
        catch (System.Net.Sockets.SocketException ex)
        {
            Log.Error($"Could not listen for other programs on port {port}; the gallery opens with the wrist light only", ex);
            return null;
        }
    }

    [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
    private static extern uint TimeBeginPeriod(uint milliseconds);

    [DllImport("winmm.dll", EntryPoint = "timeEndPeriod")]
    private static extern uint TimeEndPeriod(uint milliseconds);

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions
            {
                UseHeadlessDrawing = false,
                FrameBufferFormat = PixelFormat.Rgba8888,
                OverlayPopups = true,
            })
            .WithInterFont()
            .LogToTrace();
}
