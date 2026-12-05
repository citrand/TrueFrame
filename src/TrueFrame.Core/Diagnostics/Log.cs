using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace TrueFrame.Core.Diagnostics;

/// <summary>How much goes into the log file, and whether names of files and folders are kept.</summary>
public enum LogDetail
{
    /// <summary>Errors only, with paths masked. The regular build.</summary>
    Minimal,

    /// <summary>Everything, as it is. For investigating on one's own machine.</summary>
    Full,

    /// <summary>Everything, with paths and names masked. For a log that is handed to someone else.</summary>
    Masked,
}

/// <summary>
/// The log file of the application. What is written depends on <see cref="Detail"/>, which is fixed
/// by the kind of build.
/// </summary>
public static partial class Log
{
    private const long MaxBytes = 4 * 1024 * 1024;
    private static readonly Lock Gate = new();

    public static LogDetail Detail { get; set; } = LogDetail.Minimal;

    /// <summary>The file lines are appended to; nothing is written while it is null.</summary>
    public static string? FilePath { get; set; }

    /// <summary>Whether <see cref="Info"/> lines are written at all.</summary>
    public static bool IsDetailed => Detail != LogDetail.Minimal;

    private static bool Masks => Detail != LogDetail.Full;

    /// <summary>Starts a log file, keeping one previous file once it has grown large.</summary>
    public static void Open(string path, LogDetail detail)
    {
        Detail = detail;
        FilePath = path;
        try
        {
            if (new FileInfo(path) is { Exists: true, Length: > MaxBytes })
            {
                File.Move(path, path + ".old", overwrite: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>A line for investigating; left out of the regular build.</summary>
    public static void Info(string message)
    {
        if (IsDetailed)
        {
            Write(message);
        }
    }

    /// <summary>Something that went wrong. Written by every build.</summary>
    public static void Error(string message, Exception? exception = null) =>
        Write(exception is null ? $"ERROR {message}" : $"ERROR {message}: {exception}");

    /// <summary>
    /// A file or folder for use in a message: the path itself, or with masking a short code that
    /// stays the same for the same path, followed by the extension, so that lines about one file can
    /// still be told to belong together.
    /// </summary>
    public static string Path(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return "<none>";
        }

        return Masks ? $"<path {Code(path)}{Extension(path)}>" : path;
    }

    /// <summary>A name that says something about the user, such as a world or a folder name.</summary>
    public static string Name(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return "<none>";
        }

        return Masks ? $"<name {Code(name)}>" : name;
    }

    /// <summary>
    /// Takes paths out of free text such as the message of an exception: anything that starts like a
    /// Windows path, up to the end of the line or a quote, and the name of the user wherever it shows.
    /// </summary>
    public static string MaskText(string text)
    {
        text = WindowsPath().Replace(text, "<path>");
        var user = Environment.UserName;
        if (user.Length >= 3)
        {
            text = text.Replace(user, "<user>", StringComparison.OrdinalIgnoreCase);
        }

        return text;
    }

    private static void Write(string message)
    {
        if (FilePath is not { } path)
        {
            return;
        }

        if (Masks)
        {
            message = MaskText(message);
        }

        try
        {
            lock (Gate)
            {
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The log must never get in the way of the application.
        }
    }

    private static string Code(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToUpperInvariant())), 0, 4).ToLowerInvariant();

    private static string Extension(string path)
    {
        var extension = System.IO.Path.GetExtension(path);
        return extension.Length is > 1 and <= 6 ? extension.ToLowerInvariant() : string.Empty;
    }

    // A drive or a network share, then everything up to a quote or the end of the line: a path may
    // contain spaces, so there is no telling where it ends before that.
    [GeneratedRegex("""(?:[A-Za-z]:[\\/]|\\\\)[^"'\r\n<>|]*""")]
    private static partial Regex WindowsPath();
}
