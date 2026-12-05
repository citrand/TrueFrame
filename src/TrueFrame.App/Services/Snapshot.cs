using TrueFrame.Overlay;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using TrueFrame.App.ViewModels;

namespace TrueFrame.App.Services;

/// <summary>
/// Development aid (<c>--snapshot &lt;folder&gt;</c>): renders the VR panels to PNG files without SteamVR
/// and exercises the same mouse-input path the laser pointer uses.
/// </summary>
internal static class Snapshot
{
    public static void Run(string folder, GalleryViewModel viewModel, VrPanel gallery, VrPanel days, VrPanel controls, VrPanel toolbar, VrPanel viewerSettings, Action exit)
    {
        Directory.CreateDirectory(folder);

        var step = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        timer.Tick += (_, _) =>
        {
            switch (step++)
            {
                case 0:
                    viewModel.CloseViewerCommand.Execute(null);

                    // Click the second thumbnail like the laser pointer would.
                    var point = new Point(470, 190);
                    gallery.Window.MouseMove(point, RawInputModifiers.None);
                    gallery.Window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
                    gallery.Window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
                    break;

                case 1:
                    viewModel.IsSettingsOpen = true;
                    File.WriteAllText(
                        Path.Combine(folder, "selection.txt"),
                        viewModel.SelectedPhoto?.Details ?? "(nothing selected)");
                    break;

                case 2:
                    SavePreview(Path.Combine(folder, "preview-settings.png"), gallery, days, controls);
                    viewModel.IsSettingsOpen = false;
                    SavePreview(Path.Combine(folder, "preview.png"), gallery, days, controls);
                    toolbar.Invalidate();
                    toolbar.Tick(render: true);
                    toolbar.SavePreview(Path.Combine(folder, "preview-toolbar.png"));
                    viewerSettings.Invalidate();
                    viewerSettings.Tick(render: true);
                    viewerSettings.SavePreview(Path.Combine(folder, "preview-photo-settings.png"));
                    using (var file = File.Create(Path.Combine(folder, "preview-frame.png")))
                    {
                        // The soft frame behind an enlarged 16:9 photo, with a grey block for the photo.
                        var frame = PhotoTexture.SoftFrame(2.1f, 1.18f, (float)viewModel.ViewerFrameMeters, (float)viewModel.ViewerFrameDarkness, out var frameWidth, out var frameHeight);
                        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(frameWidth + 120, frameHeight + 120));
                        VrPanel.DrawBackdrop(surface.Canvas, frameWidth + 120, frameHeight + 120);
                        using var soft = SkiaSharp.SKImage.FromPixelCopy(
                            new SkiaSharp.SKImageInfo(frame.Width, frame.Height, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Premul),
                            frame.Pixels);
                        surface.Canvas.DrawImage(soft, 60, 60);
                        var pixelsPerMeter = frameWidth / (2.1f + (float)viewModel.ViewerFrameMeters * 2);
                        var edge = (float)viewModel.ViewerFrameMeters * pixelsPerMeter;
                        using var photo = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(0x9A, 0x8F, 0x88) };
                        surface.Canvas.DrawRect(60 + edge, 60 + edge, 2.1f * pixelsPerMeter, 1.18f * pixelsPerMeter, photo);
                        using var image = surface.Snapshot();
                        image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 90).SaveTo(file);
                    }

                    using (var file = File.Create(Path.Combine(folder, "preview-wrist.png")))
                    {
                        // The wrist light: gallery shown, gallery hidden, and each with the other hand on it.
                        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(4 * 160, 160));
                        VrPanel.DrawBackdrop(surface.Canvas, 4 * 160, 160);
                        var looks = new[] { (true, false), (true, true), (false, false), (false, true) };
                        for (var i = 0; i < looks.Length; i++)
                        {
                            var glow = PhotoTexture.WristGlow(looks[i].Item1, looks[i].Item2);
                            using var image = SkiaSharp.SKImage.FromPixelCopy(
                                new SkiaSharp.SKImageInfo(glow.Width, glow.Height, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Premul),
                                glow.Pixels);
                            surface.Canvas.DrawImage(image, i * 160 + 16, 16);
                        }

                        using var picture = surface.Snapshot();
                        picture.Encode(SkiaSharp.SKEncodedImageFormat.Png, 90).SaveTo(file);
                    }

                    File.WriteAllText(Path.Combine(folder, "timings.txt"), Measure(viewModel, gallery, days));
                    timer.Stop();
                    exit();
                    break;
            }
        };
        timer.Start();
    }
    /// <summary>
    /// Saves the gallery as it would look in VR: its panels at their places on the canvas, over a bright
    /// backdrop so the translucent parts show. (Depth cannot be shown in a flat picture.)
    /// </summary>
    private static void SavePreview(string path, VrPanel gallery, VrPanel days, VrPanel controls)
    {
        const int margin = 60;
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(1600 + margin * 2, 1000 + margin * 2));
        var canvas = surface.Canvas;
        VrPanel.DrawBackdrop(canvas, 1600 + margin * 2, 1000 + margin * 2);
        foreach (var (panel, x, y) in new[] { (gallery, 962, 476), (days, 150, 450), (controls, 962, 944) })
        {
            panel.Invalidate();
            panel.Tick(render: true);
            panel.DrawFrame(canvas, margin + x - (float)panel.Window.Width / 2, margin + y - (float)panel.Window.Height / 2);
        }

        using var image = surface.Snapshot();
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 90);
        using var stream = File.Create(path);
        data.SaveTo(stream);
    }

    /// <summary>Times the per-frame work of the gallery: idle frames, pointer moves and scrolling.</summary>
    private static string Measure(GalleryViewModel viewModel, VrPanel gallery, VrPanel days)
    {
        viewModel.IsSettingsOpen = false;
        viewModel.SelectedDay = viewModel.Days.OrderByDescending(d => d.Photos.Count).FirstOrDefault();
        var report = new System.Text.StringBuilder();

        void Time(string name, int count, Action<int> action)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < count; i++)
            {
                action(i);
            }

            report.AppendLine($"{name}: {watch.Elapsed.TotalMilliseconds / count:0.00} ms");
        }

        Time("warm-up", 5, _ => gallery.Tick(render: true));
        Time("idle frame", 30, _ => gallery.Tick(render: true));
        Time("pointer move only", 30, i => gallery.Window.MouseMove(new Point(600 + i * 10, 500), RawInputModifiers.None));
        Time("pointer move + frame", 30, i =>
        {
            gallery.Window.MouseMove(new Point(600 + i * 10, 400), RawInputModifiers.None);
            gallery.Tick(render: true);
        });
        Time("gallery scroll + frame", 200, _ =>
        {
            gallery.Window.MouseWheel(new Point(600, 500), new Vector(0, -0.3), RawInputModifiers.None);
            gallery.Tick(render: true);
        });

        report.AppendLine($"direct input: {gallery.HasDirectInput}");
        Time("laser leaves and returns + frame", 30, i =>
        {
            gallery.Feed(
                new OverlayInput(OverlayInputKind.Leave, 0, 0, 0, 0),
                new OverlayInput(OverlayInputKind.Move, 700 + i * 20, 300 + i * 10, 0, 0));
            gallery.Tick(render: true);
        });
        var picked = new HashSet<object?>();
        Time("click on a day + frame", 20, i =>
        {
            float x = 150, y = 100 + i % 5 * 80;
            days.Feed(
                new OverlayInput(OverlayInputKind.Move, x, y, 0, 0),
                new OverlayInput(OverlayInputKind.Down, x, y, 0, 0),
                new OverlayInput(OverlayInputKind.Up, x, y, 0, 0));
            days.Tick(render: true);
            gallery.Tick(render: true);
            picked.Add(viewModel.SelectedDay);
        });
        report.AppendLine($"days selected by those clicks: {picked.Count}");
        Time("scroll past the end + frame", 60, _ =>
        {
            gallery.Scroll(new Vector(0, -40));
            gallery.Tick(render: true);
        });
        Time("scroll past the start + frame", 60, _ =>
        {
            gallery.Scroll(new Vector(0, 40));
            gallery.Tick(render: true);
        });

        var scroll = Avalonia.Controls.ControlExtensions.FindControl<Avalonia.Controls.ScrollViewer>(gallery.Window, "GalleryScroll")!;
        void Trace(string name, double notches, int ticks)
        {
            report.Append($"{name}:");
            for (var i = 0; i < ticks; i++)
            {
                gallery.Scroll(new Vector(0, notches));
                gallery.Tick(render: true);
                System.Threading.Thread.Sleep(11);
                report.Append($" {scroll.Offset.Y:0}");
            }

            report.AppendLine($"  (max {scroll.Extent.Height - scroll.Viewport.Height:0})");
        }

        viewModel.SelectedDay = viewModel.Days.OrderByDescending(d => d.Photos.Count).FirstOrDefault();
        gallery.Feed(new OverlayInput(OverlayInputKind.Move, 600, 500, 0, 0));
        for (var i = 0; i < 5; i++) { gallery.Tick(render: true); }
        Trace("down into the end", -1.5, 80);
        Trace("back up from the end", 0.3, 25);
        Trace("up into the start", 1.5, 80);
        Trace("back down from the start", -0.3, 25);

        // The day list at the speed of a fully tilted thumbstick (about 3000 pixels per second).
        days.Feed(new OverlayInput(OverlayInputKind.Move, 150, 450, 0, 0));
        var before = days.Phases.ToArray();
        double worst = 0, total = 0;
        var frames = 0;
        var sent = days.Captures;
        for (var i = 0; i < 300; i++)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            days.Scroll(new Vector(0, i < 150 ? -0.9 : 0.9));
            days.Tick(render: true);
            var took = watch.Elapsed.TotalMilliseconds;
            worst = Math.Max(worst, took);
            total += took;
            frames++;
            System.Threading.Thread.Sleep(4);
        }

        report.AppendLine("  per tick: " + string.Join(", ", new[] { "layout", "render", "read back", "compare+copy", "send" }.Select((name, i) => $"{name} {(days.Phases[i] - before[i]) / frames:0.00}")));
        report.AppendLine($"day list scroll + frame: {total / frames:0.00} ms, worst {worst:0.0} ms, {days.Captures - sent} frames, {(days.Window as Views.DayListWindow)?.DescribeScroll()}");

        // Does the last frame of a scroll arrive at once, or only later?
        for (var round = 0; round < 3; round++)
        {
            gallery.Feed(new OverlayInput(OverlayInputKind.Move, 600, 500, 0, 0));
            for (var i = 0; i < 40; i++) { gallery.Tick(render: true); System.Threading.Thread.Sleep(11); }
            gallery.Scroll(new Vector(0, round == 0 ? -3 : 1));
            report.Append($"changed frames after one scroll input, by tick (photos {scroll.Offset.Y:0}):");
            for (var i = 0; i < 300; i++)
            {
                var changes = gallery.Changes;
                gallery.Tick(render: true);
                if (gallery.Changes != changes) { report.Append($" {i}@{scroll.Offset.Y:0}"); }
                System.Threading.Thread.Sleep(11);
            }

            report.AppendLine();
        }

        // Pull past the end, hold, then let go.
        report.Append("bounce (offset+pull):");
        for (var i = 0; i < 160; i++)
        {
            if (i < 90) { gallery.Scroll(new Vector(0, -0.9)); }
            gallery.Tick(render: true);
            System.Threading.Thread.Sleep(10);
            if (i % 4 == 0) { report.Append(" " + (gallery.Window as Views.GalleryWindow)!.DescribeScroll()); }
        }

        report.AppendLine();

        var captures = gallery.Captures;
        for (var i = 0; i < 100; i++) { gallery.Tick(render: true); }
        report.AppendLine($"frames read back in 100 idle ticks: {gallery.Captures - captures}");
        return report.ToString();
    }
}
