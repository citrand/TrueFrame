using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Platform;
using TrueFrame.Overlay;

namespace TrueFrame.App.Services;

/// <summary>
/// Shows a headless Avalonia window on a SteamVR overlay: rendered frames go to the overlay's texture
/// and the overlay's laser-pointer events come back as mouse input.
/// </summary>
internal sealed class VrPanel
{
    /// <summary>
    /// Wheel notches per unit of SteamVR smooth scrolling (one notch scrolls about 50 pixels). A thumbstick
    /// held fully over was measured to send about 20 units per second, so this gives roughly 3000 pixels,
    /// a little over three pages of the gallery, per second at full tilt.
    /// </summary>
    private const double ScrollSpeed = 3;

    /// <summary>
    /// Time constant of the scroll glide. Scroll input is paid out over the following frames, most of it
    /// within this time, which smooths the uneven steps it arrives in and lets the list coast to a stop.
    /// </summary>
    private const double ScrollGlideSeconds = 0.12;

    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private Vector _scrollPending;
    private double _lastTick;

    private byte[] _shown = [];
    private byte[] _converted = [];
    private bool _uploadPending = true;
    private bool _pressed;
    private Point _lastPoint;
    private VrOverlay? _overlay;

    /// <summary>Without a change notification from the renderer, look for changes at least this often.</summary>
    private const double MaxSecondsBetweenCaptures = 0.25;

    private bool _sceneChanged = true;
    private int _resend;
    private double _lastCapture;

    public VrPanel(Window window)
    {
        Window = window;
        window.Show();
        BindDirectInput();

        // Reading a frame back is the expensive part of a tick (it copies the whole frame and pushes the
        // garbage collector), so it is only done after the renderer reported a change.
        // Avalonia does not expose the renderer publicly, so it is fetched by name. If that ever stops
        // working, the panel simply reads back every frame again.
        const System.Reflection.BindingFlags any =
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        try
        {
            var renderer = typeof(TopLevel).GetProperty("Renderer", any)?.GetValue(window);
            var changed = renderer?.GetType().GetEvent("SceneInvalidated", any);
            if (changed?.EventHandlerType is { } handlerType && changed.GetAddMethod(true) is { } subscribe)
            {
                // Build a handler with whatever parameters the event declares; they are not needed.
                var parameters = handlerType.GetMethod("Invoke")!.GetParameters()
                    .Select(parameter => System.Linq.Expressions.Expression.Parameter(parameter.ParameterType))
                    .ToArray();
                var body = System.Linq.Expressions.Expression.Call(
                    System.Linq.Expressions.Expression.Constant(this),
                    typeof(VrPanel).GetMethod(nameof(OnSceneInvalidated), any)!);
                var handler = System.Linq.Expressions.Expression.Lambda(handlerType, body, parameters).Compile();
                subscribe.Invoke(renderer, [handler]);
                _hasChangeNotifications = true;
            }
        }
        catch (Exception)
        {
            // Fall back to reading every frame.
        }
    }

    private void OnSceneInvalidated() => _sceneChanged = true;

    private readonly bool _hasChangeNotifications;

    /// <summary>Paints something like a sunny VRChat world, sky above and ground below, as a backdrop for previews.</summary>
    public static void DrawBackdrop(SkiaSharp.SKCanvas canvas, int width, int height)
    {
        using var backdrop = new SkiaSharp.SKPaint();
        backdrop.Shader = SkiaSharp.SKShader.CreateLinearGradient(
            new SkiaSharp.SKPoint(0, 0),
            new SkiaSharp.SKPoint(0, height),
            [new SkiaSharp.SKColor(0x6F, 0xB7, 0xF2), new SkiaSharp.SKColor(0xDC, 0xEE, 0xF8), new SkiaSharp.SKColor(0x8F, 0xB8, 0x78), new SkiaSharp.SKColor(0x4F, 0x7A, 0x4A)],
            [0f, 0.55f, 0.56f, 1f],
            SkiaSharp.SKShaderTileMode.Clamp);
        canvas.DrawPaint(backdrop);
    }

    /// <summary>Draws the frame last sent, with its transparency, at the given place.</summary>
    public void DrawFrame(SkiaSharp.SKCanvas canvas, float x, float y)
    {
        int width = (int)Window.Width, height = (int)Window.Height;
        if (_shown.Length != width * height * 4)
        {
            return;
        }

        var info = new SkiaSharp.SKImageInfo(width, height, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Premul);
        using var frame = SkiaSharp.SKImage.FromPixelCopy(info, _shown);
        canvas.DrawImage(frame, x, y);
    }

    /// <summary>
    /// Saves the frame last sent as it would look in VR: laid over a bright backdrop, so the
    /// translucent and empty parts of the panel show. (A plain PNG of the frame loses its transparency.)
    /// </summary>
    public void SavePreview(string path)
    {
        const int margin = 60;
        int width = (int)Window.Width + margin * 2, height = (int)Window.Height + margin * 2;
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(width, height));
        DrawBackdrop(surface.Canvas, width, height);
        DrawFrame(surface.Canvas, margin, margin);
        using var image = surface.Snapshot();
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 90);
        using var stream = File.Create(path);
        data.SaveTo(stream);
    }

    /// <summary>Frames that differed from the one before, so far.</summary>
    public int Changes { get; private set; }

    /// <summary>Frames read back from Avalonia so far.</summary>
    public int Captures { get; private set; }

    /// <summary>Set when a single input step took unusually long; says which one. Cleared by the reader.</summary>
    public string? SlowInput { get; set; }

    public Window Window { get; }

    public VrOverlay? Overlay
    {
        get => _overlay;
        set
        {
            _overlay = value;
            _uploadPending = true;
        }
    }

    /// <summary>Frames sent to SteamVR so far.</summary>
    public int Uploads { get; private set; }

    /// <summary>Laser-pointer events received so far.</summary>
    public int Inputs { get; private set; }

    /// <summary>
    /// Sends the next frame even when it equals the previous one. SteamVR can drop a texture that was
    /// sent before the overlay was first shown, and an unchanged panel would never send it again.
    /// </summary>
    public void Invalidate() => _uploadPending = true;

    /// <summary>Width divided by height of the panel.</summary>
    public float Aspect => (float)(Window.Width / Window.Height);

    /// <summary>
    /// Forwards pending laser input and, when <paramref name="render"/> is set, renders a frame and
    /// uploads it if it differs from the one on the overlay.
    /// </summary>
    private double _lateResend1 = double.MaxValue;
    private double _lateResend2 = double.MaxValue;
    private bool _again; // The upload under way repeats a frame and does not ask for repeats itself.

    public void Tick(bool render)
    {
        var now = _clock.Elapsed.TotalSeconds;
        var elapsed = Math.Clamp(now - _lastTick, 0, 0.1);
        _lastTick = now;

        if (_overlay is { } overlay)
        {
            ForwardInput(overlay.TryReadInput);
        }

        var afterInput = _clock.Elapsed.TotalSeconds;
        if (render)
        {
            Advancing?.Invoke(elapsed);
            Glide(elapsed);
            var uploads = Uploads;
            Present();
            if (Uploads != uploads)
            {
                _resend = 2;
                if (_again)
                {
                    _again = false;
                }
                else
                {
                    _lateResend1 = now + 0.3;
                    _lateResend2 = now + 1.2;
                }
            }
            else if (_resend > 0)
            {
                // See VrOverlay.ResendTexture: make sure the last frame of a burst arrives.
                _resend--;
                _overlay?.ResendTexture();
            }
            else if (now > _lateResend1)
            {
                // Handing the same texture over again is not always enough: right after starting, the
                // large photo panel stayed empty until something on it changed, although its frame had
                // been sent and sent again. So a little later, and once more after that, the frame is
                // written into a new texture, as if it had changed.
                _lateResend1 = _lateResend2;
                _lateResend2 = double.MaxValue;
                _overlay?.RenewTexture();
                _uploadPending = true;
                _again = true;
            }
        }
        else
        {
            _scrollPending = default;
        }

        LastInputMilliseconds = (afterInput - now) * 1000;
        LastPresentMilliseconds = (_clock.Elapsed.TotalSeconds - afterInput) * 1000;
    }

    /// <summary>How long the last tick spent on input, and on rendering and sending the frame.</summary>
    public double LastInputMilliseconds { get; private set; }

    public double LastPresentMilliseconds { get; private set; }

    /// <summary>Raised once per rendered tick with the seconds since the last one, before the frame is drawn.</summary>
    public event Action<double>? Advancing;

    /// <summary>Feeds scroll input, in wheel notches, into the glide.</summary>
    public void Scroll(Vector notches)
    {
        // Reversing direction cancels what is left of the old glide instead of fighting it.
        var x = Math.Sign(notches.X) == -Math.Sign(_scrollPending.X) ? 0 : _scrollPending.X;
        var y = Math.Sign(notches.Y) == -Math.Sign(_scrollPending.Y) ? 0 : _scrollPending.Y;
        _scrollPending = new Vector(x + notches.X, y + notches.Y);
    }

    private void Glide(double elapsed)
    {
        if (_scrollPending == default)
        {
            return;
        }

        var share = 1 - Math.Exp(-elapsed / ScrollGlideSeconds);
        var step = _scrollPending * share;
        if (Math.Abs(_scrollPending.X) + Math.Abs(_scrollPending.Y) < 0.02)
        {
            // Less than a pixel left: finish.
            step = _scrollPending;
        }

        _scrollPending -= step;
        MouseWheel(_lastPoint, step);
    }

    /// <summary>
    /// SteamVR sends pointer and scroll events at the headset's frame rate, and every event handed to
    /// Avalonia costs a layout pass. A burst is therefore folded into at most one move per tick, and
    /// scrolling goes into the glide; presses and releases keep their place in the sequence.
    /// </summary>
    private void ForwardInput(InputSource source)
    {
        var moved = false;
        double scrollX = 0, scrollY = 0;

        void FlushMove()
        {
            if (moved)
            {
                moved = false;
                Timed("move", () => MouseMove(_lastPoint, _pressed ? RawInputModifiers.LeftMouseButton : RawInputModifiers.None));
            }
        }

        while (Timed("read event", () => source(out _next)))
        {
            var input = _next;
            Inputs++;
            switch (input.Kind)
            {
                case OverlayInputKind.Move:
                    _lastPoint = new Point(input.X, input.Y);
                    moved = true;
                    break;

                case OverlayInputKind.Scroll:
                    scrollX += input.ScrollX;
                    scrollY += input.ScrollY;
                    break;

                case OverlayInputKind.Down:
                    _lastPoint = new Point(input.X, input.Y);
                    moved = true;
                    FlushMove();
                    _pressed = true;
                    Timed("press", () => MouseDown(_lastPoint));
                    break;

                case OverlayInputKind.Up:
                    _lastPoint = new Point(input.X, input.Y);
                    moved = true;
                    FlushMove();
                    Release();
                    break;

                case OverlayInputKind.Leave:
                    FlushMove();
                    Release();

                    // Move the pointer off the panel so nothing stays highlighted.
                    Timed("leave", () => MouseMove(new Point(-10, -10), RawInputModifiers.None));
                    break;
            }
        }

        FlushMove();
        LastScrollInput = new Vector(scrollX, scrollY);
        if (scrollX != 0 || scrollY != 0)
        {
            Scroll(new Vector(scrollX * ScrollSpeed, scrollY * ScrollSpeed));
        }
    }

    private OverlayInput _next;

    /// <summary>Raw scroll input of the last tick, and what the glide still has to pay out; for diagnostics.</summary>
    public Vector LastScrollInput { get; private set; }

    public Vector ScrollPending => _scrollPending;

    public Point LastPoint => _lastPoint;

    private delegate bool InputSource(out OverlayInput input);

    /// <summary>Feeds laser input as if SteamVR had sent it; used to measure the panel without a headset.</summary>
    public void Feed(params OverlayInput[] inputs)
    {
        var index = 0;
        ForwardInput((out OverlayInput input) =>
        {
            input = index < inputs.Length ? inputs[index] : default;
            return index++ < inputs.Length;
        });
    }

    private void Timed(string step, Action action) => Timed(step, () => { action(); return true; });

    private bool Timed(string step, Func<bool> action)
    {
        var start = _clock.Elapsed.TotalMilliseconds;
        var result = action();
        var took = _clock.Elapsed.TotalMilliseconds - start;
        if (took > 40)
        {
            var entry = $"{step} took {took:0} ms";
            SlowInput = SlowInput is null ? entry : $"{SlowInput}, {entry}";
        }

        return result;
    }

    // The input helpers of Avalonia.Headless lay out and render the window around every single event.
    // A click (move, press, move, release) arriving in one tick would render four times, so events go
    // straight to the window implementation and the frame is rendered once, in Present.
    // That implementation is internal to Avalonia, so its methods are bound by name; when one cannot
    // be bound, the public helper is used instead.
    private Action<Point, RawInputModifiers>? _move;
    private Action<Point, MouseButton, RawInputModifiers>? _down;
    private Action<Point, MouseButton, RawInputModifiers>? _up;
    private Action<Point, Vector, RawInputModifiers>? _wheel;

    private void BindDirectInput()
    {
        _move = Bind<Action<Point, RawInputModifiers>>("MouseMove");
        _down = Bind<Action<Point, MouseButton, RawInputModifiers>>("MouseDown");
        _up = Bind<Action<Point, MouseButton, RawInputModifiers>>("MouseUp");
        _wheel = Bind<Action<Point, Vector, RawInputModifiers>>("MouseWheel");
    }

    private T? Bind<T>(string name) where T : Delegate
    {
        try
        {
            var target = Window.PlatformImpl;
            var parameters = typeof(T).GetMethod("Invoke")!.GetParameters().Select(parameter => parameter.ParameterType).ToArray();
            var method = target?.GetType().GetInterface("Avalonia.Headless.IHeadlessWindow")?.GetMethod(name, parameters);
            return method is null ? null : (T)Delegate.CreateDelegate(typeof(T), target, method);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Whether input bypasses the per-event rendering of the public helpers.</summary>
    public bool HasDirectInput => _move is not null && _down is not null && _up is not null && _wheel is not null;

    private void MouseMove(Point point, RawInputModifiers modifiers)
    {
        if (_move is { } move)
        {
            move(point, modifiers);
        }
        else
        {
            Window.MouseMove(point, modifiers);
        }
    }

    private void MouseDown(Point point)
    {
        if (_down is { } down)
        {
            down(point, MouseButton.Left, RawInputModifiers.None);
        }
        else
        {
            Window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        }
    }

    private void MouseUp(Point point)
    {
        if (_up is { } up)
        {
            up(point, MouseButton.Left, RawInputModifiers.None);
        }
        else
        {
            Window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        }
    }

    private void MouseWheel(Point point, Vector delta)
    {
        if (_wheel is { } wheel)
        {
            wheel(point, delta, RawInputModifiers.None);
        }
        else
        {
            Window.MouseWheel(point, delta, RawInputModifiers.None);
        }
    }

    private void Release()
    {
        if (_pressed)
        {
            _pressed = false;
            Timed("release", () => MouseUp(_lastPoint));
        }
    }

    /// <summary>Milliseconds spent so far on: layout, rendering, reading the frame back, comparing and copying it, sending it.</summary>
    public double[] Phases { get; } = new double[5];

    /// <summary>Renders a frame and sends it to the overlay when it changed.</summary>
    private unsafe void Present()
    {
        // Let Avalonia render first; that is what raises the change notification.
        var t0 = _clock.Elapsed.TotalMilliseconds;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var t1 = _clock.Elapsed.TotalMilliseconds;
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();

        // The renderer reports a change through the dispatcher after it has drawn the frame. Without
        // collecting that report here it would only be seen on the next tick: every frame would be shown
        // one update late and the last frame of a scroll later still.
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var t2 = _clock.Elapsed.TotalMilliseconds;
        Phases[0] += t1 - t0;
        Phases[1] += t2 - t1;

        var now = _clock.Elapsed.TotalSeconds;
        if (_hasChangeNotifications && !_sceneChanged && !_uploadPending && now - _lastCapture < MaxSecondsBetweenCaptures)
        {
            return;
        }

        _sceneChanged = false;
        _lastCapture = now;
        Captures++;
        using var frame = Window.GetLastRenderedFrame();
        Phases[2] += _clock.Elapsed.TotalMilliseconds - t2;
        if (frame is null)
        {
            return;
        }

        var t3 = _clock.Elapsed.TotalMilliseconds;
        using var buffer = frame.Lock();
        var width = buffer.Size.Width;
        var height = buffer.Size.Height;
        var length = width * height * 4;
        if (_shown.Length != length)
        {
            _shown = new byte[length];
            _uploadPending = true;
        }

        var pixels = Pixels(buffer, width, height, length);
        if (!_uploadPending && pixels.SequenceEqual(_shown))
        {
            return;
        }

        Changes++;
        pixels.CopyTo(_shown);
        Phases[3] += _clock.Elapsed.TotalMilliseconds - t3;
        var t4 = _clock.Elapsed.TotalMilliseconds;
        _uploadPending = false;
        if (_overlay is { } overlay)
        {
            overlay.SetPixels(pixels, width, height);
            Uploads++;
        }

        Phases[4] += _clock.Elapsed.TotalMilliseconds - t4;
    }

    /// <summary>The frame as tightly packed RGBA, without copying when the frame already has that layout.</summary>
    private unsafe ReadOnlySpan<byte> Pixels(ILockedFramebuffer buffer, int width, int height, int length)
    {
        var source = (byte*)buffer.Address;
        var isRgba = buffer.Format == PixelFormat.Rgba8888;
        if (isRgba && buffer.RowBytes == width * 4)
        {
            return new ReadOnlySpan<byte>(source, length);
        }

        if (_converted.Length != length)
        {
            _converted = new byte[length];
        }

        for (var y = 0; y < height; y++)
        {
            new ReadOnlySpan<byte>(source + y * buffer.RowBytes, width * 4).CopyTo(_converted.AsSpan(y * width * 4));
        }

        if (!isRgba)
        {
            // BGRA: SteamVR expects RGBA.
            for (var i = 0; i < length; i += 4)
            {
                (_converted[i], _converted[i + 2]) = (_converted[i + 2], _converted[i]);
            }
        }

        return _converted;
    }
}
