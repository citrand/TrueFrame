using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace TrueFrame.Overlay;

/// <summary>
/// Resolves <c>openvr_api</c> for the vendored bindings. A copy next to the executable wins;
/// otherwise the library that ships with the installed SteamVR runtime is used, so TrueFrame
/// does not have to redistribute the binary.
/// </summary>
internal static class OpenVrNativeLibrary
{
    private const string LibraryName = "openvr_api";
    private static int _registered;

    public static void EnsureRegistered()
    {
        if (Interlocked.Exchange(ref _registered, 1) == 0)
        {
            NativeLibrary.SetDllImportResolver(typeof(OpenVrNativeLibrary).Assembly, Resolve);
        }
    }

    public static string? FindLibraryPath()
    {
        var local = Path.Combine(AppContext.BaseDirectory, LibraryName + ".dll");
        if (File.Exists(local))
        {
            return local;
        }

        foreach (var runtime in ReadRuntimePaths())
        {
            var candidate = Path.Combine(runtime, "bin", "win64", LibraryName + ".dll");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(name, LibraryName, StringComparison.OrdinalIgnoreCase))
        {
            return IntPtr.Zero;
        }

        var path = FindLibraryPath();
        return path is not null && NativeLibrary.TryLoad(path, out var handle) ? handle : IntPtr.Zero;
    }

    /// <summary>Reads the "runtime" entries of %LOCALAPPDATA%\openvr\openvrpaths.vrpath.</summary>
    private static IEnumerable<string> ReadRuntimePaths()
    {
        var file = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "openvr", "openvrpaths.vrpath");

        var paths = new List<string>();
        try
        {
            if (File.Exists(file))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                if (doc.RootElement.TryGetProperty("runtime", out var runtime)
                    && runtime.ValueKind == JsonValueKind.Array)
                {
                    foreach (var entry in runtime.EnumerateArray())
                    {
                        if (entry.ValueKind == JsonValueKind.String && entry.GetString() is { Length: > 0 } p)
                        {
                            paths.Add(p);
                        }
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
        }

        return paths;
    }
}
