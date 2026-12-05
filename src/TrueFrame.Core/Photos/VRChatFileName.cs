using System.Globalization;
using System.Text.RegularExpressions;

namespace TrueFrame.Core.Photos;

/// <summary>
/// Parses the metadata VRChat encodes in screenshot file names, for example
/// <c>VRChat_2026-12-05_21-03-44.512_3840x2160.png</c> (current format) or
/// <c>VRChat_1920x1080_2021-05-01_12-34-56.789.png</c> (legacy format).
/// </summary>
public static partial class VRChatFileName
{
    [GeneratedRegex(@"(?<!\d)(\d{4})-(\d{2})-(\d{2})_(\d{2})-(\d{2})-(\d{2})(?:\.(\d{3}))?(?!\d)")]
    private static partial Regex TimestampRegex();

    [GeneratedRegex(@"(?<!\d)(\d{2,5})x(\d{2,5})(?!\d)")]
    private static partial Regex ResolutionRegex();

    public static bool TryParseTimestamp(string fileName, out DateTime takenAt)
    {
        takenAt = default;
        var m = TimestampRegex().Match(fileName);
        if (!m.Success)
        {
            return false;
        }

        var text = $"{m.Groups[1].Value}-{m.Groups[2].Value}-{m.Groups[3].Value} " +
                   $"{m.Groups[4].Value}:{m.Groups[5].Value}:{m.Groups[6].Value}." +
                   (m.Groups[7].Success ? m.Groups[7].Value : "000");

        return DateTime.TryParseExact(
            text,
            "yyyy-MM-dd HH:mm:ss.fff",
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeLocal,
            out takenAt);
    }

    public static bool TryParseResolution(string fileName, out int width, out int height)
    {
        width = 0;
        height = 0;
        var m = ResolutionRegex().Match(fileName);
        return m.Success
               && int.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, out width)
               && int.TryParse(m.Groups[2].Value, CultureInfo.InvariantCulture, out height);
    }
}
