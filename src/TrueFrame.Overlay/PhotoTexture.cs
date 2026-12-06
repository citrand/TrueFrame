using SkiaSharp;

namespace TrueFrame.Overlay;

/// <summary>Top-down RGBA8888 pixels ready to be shown on an overlay.</summary>
public sealed record PhotoTexture(byte[] Pixels, int Width, int Height)
{
    /// <summary>
    /// Decodes an image and scales it down so that its longest edge is at most <paramref name="maxSize"/>.
    /// Transparent pixels are flattened onto black so photos with an alpha channel stay readable.
    /// The image is mirrored left to right first when <paramref name="mirrored"/> is set, then turned
    /// clockwise by <paramref name="quarterTurns"/> times 90 degrees.
    /// </summary>
    public static PhotoTexture? Load(string path, int maxSize, int quarterTurns = 0, bool mirrored = false)
    {
        var turns = ((quarterTurns % 4) + 4) % 4;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var source = SKBitmap.Decode(stream);
            if (source is null || source.Width <= 0 || source.Height <= 0)
            {
                return null;
            }

            var scale = Math.Min(1.0, maxSize / (double)Math.Max(source.Width, source.Height));
            var width = Math.Max(1, (int)Math.Round(source.Width * scale));
            var height = Math.Max(1, (int)Math.Round(source.Height * scale));

            // A quarter turn swaps the edges of the texture; the picture is then drawn turned around
            // the corner that ends up at the top left.
            var sideways = turns % 2 == 1;
            var (textureWidth, textureHeight) = sideways ? (height, width) : (width, height);
            return Render(textureWidth, textureHeight, canvas =>
            {
                switch (turns)
                {
                    case 1:
                        canvas.Translate(textureWidth, 0);
                        break;
                    case 2:
                        canvas.Translate(textureWidth, textureHeight);
                        break;
                    case 3:
                        canvas.Translate(0, textureHeight);
                        break;
                }

                canvas.RotateDegrees(turns * 90);
                if (mirrored)
                {
                    // Written last, so it reaches the picture first: mirrored, then turned.
                    canvas.Translate(width, 0);
                    canvas.Scale(-1, 1);
                }

                using var image = SKImage.FromBitmap(source);
                using var paint = new SKPaint { IsAntialias = true };
                canvas.DrawImage(
                    image,
                    new SKRect(0, 0, width, height),
                    new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear),
                    paint);
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>A neutral panel with a message, shown when there is no photo to display.</summary>
    public static PhotoTexture Placeholder(string message, int width = 1024, int height = 576) =>
        Render(width, height, canvas =>
        {
            canvas.Clear(new SKColor(0x20, 0x20, 0x20));
            using var font = new SKFont(SKTypeface.Default, height / 14f);
            using var paint = new SKPaint { Color = new SKColor(0xD0, 0xD0, 0xD0), IsAntialias = true };
            canvas.DrawText(message, width / 2f, height / 2f, SKTextAlign.Center, font, paint);
        });

    /// <summary>
    /// The light worn on the wrist that shows and hides the gallery: a soft glow without an edge,
    /// bluish while the gallery is shown and white while it is hidden, brighter while the other hand
    /// is on it.
    /// </summary>
    public static PhotoTexture WristGlow(bool on, bool touched, int size = 128) =>
        Render(size, size, canvas =>
        {
            canvas.Clear(SKColors.Transparent);
            DrawWristGlow(canvas, on, touched, size);
        });

    /// <summary>How many looks <see cref="WristGlowSheet"/> holds.</summary>
    public const int WristGlowLooks = 4;

    /// <summary>Which look of <see cref="WristGlowSheet"/>, counted from the left, is the one asked for.</summary>
    public static int WristGlowLook(bool on, bool touched) => (on ? 1 : 0) + (touched ? 2 : 0);

    /// <summary>
    /// Every look of the wrist light side by side in one texture, so that it is handed to SteamVR a
    /// single time and the look is then chosen by showing a part of it.
    /// </summary>
    public static PhotoTexture WristGlowSheet(int size = 128) =>
        Render(size * WristGlowLooks, size, canvas =>
        {
            canvas.Clear(SKColors.Transparent);
            foreach (var on in new[] { false, true })
            {
                foreach (var touched in new[] { false, true })
                {
                    canvas.Save();
                    canvas.Translate(WristGlowLook(on, touched) * size, 0);
                    DrawWristGlow(canvas, on, touched, size);
                    canvas.Restore();
                }
            }
        });

    private static void DrawWristGlow(SKCanvas canvas, bool on, bool touched, int size)
    {
        var center = new SKPoint(size / 2f, size / 2f);
        var color = on ? new SKColor(0x8C, 0xD2, 0xFF) : new SKColor(0xFF, 0xF6, 0xE8);
        var core = (byte)(touched ? 0xFF : 0xF0);
        var body = (byte)(touched ? 0xF0 : 0xA0);
        using var paint = new SKPaint { IsAntialias = true };
        paint.Shader = SKShader.CreateRadialGradient(
            center,
            size / 2f,
            [SKColors.White.WithAlpha(core), color.WithAlpha(body), color.WithAlpha((byte)(body / 3)), color.WithAlpha(0)],
            [0f, touched ? 0.5f : 0.3f, touched ? 0.8f : 0.65f, 1f],
            SKShaderTileMode.Clamp);
        canvas.DrawCircle(center, size / 2f, paint);
    }

    /// <summary>
    /// The spot where a controller points on a panel: a white dot with a dark rim, so that it shows
    /// on bright and on dark content alike. Bluish while the trigger is held.
    /// </summary>
    public static PhotoTexture PointerDot(bool pressed, int size = 64) =>
        Render(size, size, canvas =>
        {
            canvas.Clear(SKColors.Transparent);
            DrawPointerDot(canvas, pressed, size);
        });

    /// <summary>How many looks <see cref="PointerDotSheet"/> holds.</summary>
    public const int PointerDotLooks = 2;

    /// <summary>
    /// Both looks of the pointer dot side by side in one texture: at rest on the left, with the trigger
    /// held on the right. Handed to SteamVR a single time, like <see cref="WristGlowSheet"/>.
    /// </summary>
    public static PhotoTexture PointerDotSheet(int size = 64) =>
        Render(size * PointerDotLooks, size, canvas =>
        {
            canvas.Clear(SKColors.Transparent);
            DrawPointerDot(canvas, pressed: false, size);
            canvas.Translate(size, 0);
            DrawPointerDot(canvas, pressed: true, size);
        });

    private static void DrawPointerDot(SKCanvas canvas, bool pressed, int size)
    {
        var center = new SKPoint(size / 2f, size / 2f);
        using var rim = new SKPaint { IsAntialias = true, Color = new SKColor(0, 0, 0, 0x90) };
        canvas.DrawCircle(center, size * 0.46f, rim);
        using var dot = new SKPaint { IsAntialias = true, Color = pressed ? new SKColor(0x8C, 0xD2, 0xFF) : SKColors.White };
        canvas.DrawCircle(center, size * 0.34f, dot);
    }

    /// <summary>
    /// The beam that leaves a controller towards the panels: a thin strip, bright at the controller
    /// (the left end) and fading out along its length.
    /// </summary>
    public static PhotoTexture PointerBeam(int width = 400, int height = 2) =>
        Render(width, height, canvas =>
        {
            canvas.Clear(SKColors.Transparent);
            using var paint = new SKPaint();
            paint.Shader = SKShader.CreateLinearGradient(
                new SKPoint(0, 0),
                new SKPoint(width, 0),
                [SKColors.White.WithAlpha(0xE0), new SKColor(0x8C, 0xD2, 0xFF).WithAlpha(0x90), new SKColor(0x8C, 0xD2, 0xFF).WithAlpha(0)],
                [0f, 0.5f, 1f],
                SKShaderTileMode.Clamp);
            canvas.DrawRect(0, 0, width, height, paint);
        });

    /// <summary>A plain black sheet of the given opacity (0 to 1), to darken what is behind it.</summary>
    public static PhotoTexture Shade(float darkness) =>
        Render(8, 8, canvas => canvas.Clear(new SKColor(0, 0, 0, (byte)Math.Clamp(MathF.Round(darkness * 255), 0, 255))));

    private const int SoftFrameSize = 640;

    /// <summary>
    /// A soft, dark frame to put behind a photo: black that is densest behind the photo's edge and
    /// fades to nothing at the edge of the texture. Sizes are in meters; <paramref name="margin"/> is
    /// how far the frame reaches out around the photo, <paramref name="darkness"/> its opacity (0 to 1)
    /// where it is densest.
    /// </summary>
    /// <remarks>
    /// The texture always has the same size and the frame is drawn into its top left corner,
    /// <paramref name="usedWidth"/> by <paramref name="usedHeight"/> pixels. That way a changed frame is
    /// written into the texture SteamVR already has, instead of making it take a new one each time.
    /// </remarks>
    public static PhotoTexture SoftFrame(float photoWidth, float photoHeight, float margin, float darkness, out int usedWidth, out int usedHeight)
    {
        // Nothing in it is sharp, so a small texture is enough.
        var scale = Math.Min(160f, SoftFrameSize / Math.Max(photoWidth + margin * 2, photoHeight + margin * 2));
        var width = usedWidth = Math.Clamp((int)MathF.Round((photoWidth + margin * 2) * scale), 8, SoftFrameSize);
        var height = usedHeight = Math.Clamp((int)MathF.Round((photoHeight + margin * 2) * scale), 8, SoftFrameSize);
        var reach = margin * scale;
        return Render(SoftFrameSize, SoftFrameSize, canvas =>
        {
            canvas.Clear(SKColors.Transparent);
            using var paint = new SKPaint
            {
                Color = new SKColor(0, 0, 0, (byte)Math.Clamp(MathF.Round(darkness * 255), 0, 255)),
                IsAntialias = true,
                MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, Math.Max(0.5f, reach / 3f)),
            };

            // A little inside the photo's edge, so the frame is at full strength where the photo ends.
            var inset = reach * 0.85f;
            canvas.DrawRoundRect(new SKRect(inset, inset, width - inset, height - inset), reach * 0.3f, reach * 0.3f, paint);
        });
    }

    private static PhotoTexture Render(int width, int height, Action<SKCanvas> draw)
    {
        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info)
                            ?? throw new InvalidOperationException("Could not create a drawing surface.");
        surface.Canvas.Clear(SKColors.Black);
        draw(surface.Canvas);
        surface.Canvas.Flush();

        var pixels = new byte[info.BytesSize];
        using var snapshot = surface.Snapshot();
        unsafe
        {
            fixed (byte* p = pixels)
            {
                if (!snapshot.ReadPixels(info, (IntPtr)p, info.RowBytes, 0, 0))
                {
                    throw new InvalidOperationException("Could not read back the rendered pixels.");
                }
            }
        }

        return new PhotoTexture(pixels, width, height);
    }
}
