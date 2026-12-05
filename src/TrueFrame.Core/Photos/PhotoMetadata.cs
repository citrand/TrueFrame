using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace TrueFrame.Core.Photos;

/// <summary>
/// What an image file says about itself: its pixel size, and from the XMP packet VRChat embeds in its
/// photos (and Lightroom keeps when exporting them) the time the photo was taken and the world it was
/// taken in. Only the head of the file is read, never the pixels.
/// </summary>
/// <param name="TakenAt">Local time the photo was taken, if the file records it.</param>
/// <param name="Width">Pixel width, if it could be read.</param>
/// <param name="Height">Pixel height, if it could be read.</param>
/// <param name="World">Name of the VRChat world, if the file records it.</param>
public sealed partial record PhotoMetadata(DateTime? TakenAt, int? Width, int? Height, string? World)
{
    public static PhotoMetadata Empty { get; } = new(null, null, null, null);

    /// <summary>Metadata sits in front of the pixels; a file that keeps more than this there is not read further.</summary>
    private const int MaxMetadataBytes = 1 << 20;

    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static ReadOnlySpan<byte> XmpKeyword => "XML:com.adobe.xmp"u8;

    private static ReadOnlySpan<byte> JpegXmpHeader => "http://ns.adobe.com/xap/1.0/\0"u8;

    [GeneratedRegex(@"xmp:CreateDate(?:\s*=\s*""|>)([^<""]+)")]
    private static partial Regex CreateDateRegex();

    [GeneratedRegex(@"vrc:WorldDisplayName(?:\s*=\s*""|>)([^<""]*)")]
    private static partial Regex WorldRegex();

    /// <summary>Reads the metadata of a PNG or JPEG file. Never throws; unreadable parts are left empty.</summary>
    public static PhotoMetadata Read(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096);
            Span<byte> signature = stackalloc byte[8];
            if (stream.ReadAtLeast(signature, signature.Length, throwOnEndOfStream: false) < signature.Length)
            {
                return Empty;
            }

            if (signature.SequenceEqual(PngSignature))
            {
                return ReadPng(stream);
            }

            if (signature[0] == 0xFF && signature[1] == 0xD8)
            {
                stream.Position = 2;
                return ReadJpeg(stream);
            }

            return Empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return Empty;
        }
    }

    private static PhotoMetadata ReadPng(Stream stream)
    {
        int? width = null, height = null;
        string? xmp = null;
        Span<byte> header = stackalloc byte[8];
        while (stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(header);
            var type = Encoding.ASCII.GetString(header[4..]);
            if (type is "IDAT" or "IEND")
            {
                break;
            }

            if (type is "IHDR" or "iTXt" && length <= MaxMetadataBytes)
            {
                var data = new byte[length];
                if (stream.ReadAtLeast(data, data.Length, throwOnEndOfStream: false) < data.Length)
                {
                    break;
                }

                if (type == "IHDR" && data.Length >= 8)
                {
                    width = (int)BinaryPrimitives.ReadUInt32BigEndian(data);
                    height = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(4));
                }
                else if (type == "iTXt")
                {
                    xmp ??= ReadXmpTextChunk(data);
                }

                stream.Seek(4, SeekOrigin.Current);
            }
            else
            {
                stream.Seek(length + 4L, SeekOrigin.Current);
            }
        }

        return FromXmp(xmp, width, height);
    }

    /// <summary>Returns the text of an iTXt chunk when it holds an uncompressed XMP packet.</summary>
    private static string? ReadXmpTextChunk(ReadOnlySpan<byte> data)
    {
        // keyword, 0, compression flag, compression method, language tag, 0, translated keyword, 0, text
        if (!data.StartsWith(XmpKeyword) || data.Length < XmpKeyword.Length + 3 || data[XmpKeyword.Length] != 0)
        {
            return null;
        }

        if (data[XmpKeyword.Length + 1] != 0)
        {
            return null;
        }

        var rest = data[(XmpKeyword.Length + 3)..];
        for (var i = 0; i < 2; i++)
        {
            var end = rest.IndexOf((byte)0);
            if (end < 0)
            {
                return null;
            }

            rest = rest[(end + 1)..];
        }

        return Encoding.UTF8.GetString(rest);
    }

    private static PhotoMetadata ReadJpeg(Stream stream)
    {
        int? width = null, height = null;
        string? xmp = null;
        Span<byte> header = stackalloc byte[4];
        while (stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) == header.Length && header[0] == 0xFF)
        {
            var marker = header[1];
            var length = BinaryPrimitives.ReadUInt16BigEndian(header[2..]) - 2;
            if (marker == 0xDA || length < 0)
            {
                break;
            }

            var isSize = marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC);
            if (isSize || marker == 0xE1)
            {
                var data = new byte[length];
                if (stream.ReadAtLeast(data, data.Length, throwOnEndOfStream: false) < data.Length)
                {
                    break;
                }

                if (isSize && data.Length >= 5)
                {
                    height = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(1));
                    width = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(3));
                    break;
                }

                if (data.AsSpan().StartsWith(JpegXmpHeader))
                {
                    xmp ??= Encoding.UTF8.GetString(data.AsSpan(JpegXmpHeader.Length));
                }
            }
            else
            {
                stream.Seek(length, SeekOrigin.Current);
            }
        }

        return FromXmp(xmp, width, height);
    }

    private static PhotoMetadata FromXmp(string? xmp, int? width, int? height)
    {
        DateTime? takenAt = null;
        string? world = null;
        if (xmp is not null)
        {
            var date = CreateDateRegex().Match(xmp);
            if (date.Success && DateTimeOffset.TryParse(
                    date.Groups[1].Value.Trim(),
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeLocal,
                    out var parsed))
            {
                takenAt = parsed.LocalDateTime;
            }

            var name = WorldRegex().Match(xmp);
            if (name.Success)
            {
                var text = WebUtility.HtmlDecode(name.Groups[1].Value).Trim();
                world = text.Length == 0 ? null : text;
            }
        }

        return new PhotoMetadata(takenAt, width, height, world);
    }
}
