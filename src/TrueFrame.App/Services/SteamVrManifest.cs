using System.Text.Json;

namespace TrueFrame.App.Services;

/// <summary>The application manifest SteamVR needs in order to start TrueFrame automatically.</summary>
internal static class SteamVrManifest
{
    public const string AppKey = "trueframe.overlay";

    /// <summary>Writes the manifest next to the executable and returns its path.</summary>
    public static string Write()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "trueframe.vrmanifest");
        var manifest = new
        {
            source = "builtin",
            applications = new[]
            {
                new
                {
                    app_key = AppKey,
                    launch_type = "binary",
                    binary_path_windows = Path.GetFileName(Environment.ProcessPath) ?? "TrueFrame.exe",
                    is_dashboard_overlay = true,
                    strings = new
                    {
                        en_us = new
                        {
                            name = "TrueFrame",
                            description = "View your VRChat photos in VR with their true colors.",
                        },
                    },
                },
            },
        };

        File.WriteAllText(path, JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
        return path;
    }
}
