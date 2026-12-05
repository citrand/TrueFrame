using System.Security.Cryptography;
using System.Text;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace TrueFrame.App.Services;

/// <summary>
/// Makes thumbnails off the UI thread. Decoding a full-size VRChat PNG just to show a small cell is
/// expensive, so every thumbnail is kept as a small JPEG on disk and read from there the next time.
/// </summary>
internal static class ImageLoader
{
    /// <summary>
    /// Only two decodes at a time, on below-normal priority: the game and the VR compositor need the
    /// CPU more than a thumbnail that is about to scroll into view.
    /// </summary>
    private static readonly SemaphoreSlim Gate = new(2);

    private static readonly string CacheFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TrueFrame", "thumbnails");

    public static async Task<Bitmap?> LoadThumbnailAsync(string path, int width, CancellationToken token = default)
    {
        try
        {
            await Gate.WaitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }

        try
        {
            return await Task.Run(() => Load(path, width, token), CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            Gate.Release();
        }
    }

    private static Bitmap? Load(string path, int width, CancellationToken token)
    {
        if (token.IsCancellationRequested)
        {
            return null;
        }

        var thread = Thread.CurrentThread;
        var priority = thread.Priority;
        thread.Priority = ThreadPriority.BelowNormal;
        try
        {
            var cached = CachePath(path, width);
            if (cached is not null && File.Exists(cached))
            {
                try
                {
                    using var stream = File.OpenRead(cached);
                    return new Bitmap(stream);
                }
                catch (Exception)
                {
                    // A damaged cache entry is simply rebuilt below.
                }
            }

            using var encoded = CreateThumbnail(path, width);
            if (encoded is null)
            {
                return null;
            }

            if (cached is not null)
            {
                TryWriteCache(cached, encoded);
            }

            using var memory = encoded.AsStream();
            return new Bitmap(memory);
        }
        catch (Exception)
        {
            // Unreadable or damaged images simply have no thumbnail.
            return null;
        }
        finally
        {
            thread.Priority = priority;
        }
    }

    private static SKData? CreateThumbnail(string path, int width)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var source = SKBitmap.Decode(stream);
        if (source is null || source.Width <= 0 || source.Height <= 0)
        {
            return null;
        }

        var scale = Math.Min(1.0, width / (double)source.Width);
        var info = new SKImageInfo(
            Math.Max(1, (int)Math.Round(source.Width * scale)),
            Math.Max(1, (int)Math.Round(source.Height * scale)),
            SKColorType.Rgba8888,
            SKAlphaType.Opaque);

        // Flatten transparency onto black, like the enlarged viewer does.
        using var surface = SKSurface.Create(info);
        surface.Canvas.Clear(SKColors.Black);
        using (var image = SKImage.FromBitmap(source))
        {
            surface.Canvas.DrawImage(
                image,
                new SKRect(0, 0, info.Width, info.Height),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }

        using var snapshot = surface.Snapshot();
        return snapshot.Encode(SKEncodedImageFormat.Jpeg, 88);
    }

    /// <summary>The cache entry depends on the file's path, size and time stamp, so edited photos get a new one.</summary>
    private static string? CachePath(string path, int width)
    {
        try
        {
            var file = new FileInfo(path);
            var key = $"{file.FullName.ToUpperInvariant()}|{file.Length}|{file.LastWriteTimeUtc.Ticks}|{width}";
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)), 0, 16);
            return Path.Combine(CacheFolder, hash + ".jpg");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void TryWriteCache(string cached, SKData encoded)
    {
        try
        {
            Directory.CreateDirectory(CacheFolder);
            var temp = cached + "." + Environment.CurrentManagedThreadId + ".tmp";
            using (var output = File.Create(temp))
            {
                encoded.SaveTo(output);
            }

            File.Move(temp, cached, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The cache is an optimization; the thumbnail is still shown.
        }
    }
}
