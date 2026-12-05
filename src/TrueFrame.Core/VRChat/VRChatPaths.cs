using System.Text.Json;

namespace TrueFrame.Core.VRChat;

/// <summary>Locates the folder VRChat saves camera photos to.</summary>
public static class VRChatPaths
{
    public static string DefaultConfigPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "AppData", "LocalLow", "VRChat", "VRChat", "config.json");

    public static string DefaultPicturesRoot =>
        Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);

    public static string ResolvePictureFolder() =>
        ResolvePictureFolder(DefaultConfigPath, DefaultPicturesRoot);

    /// <summary>
    /// Uses <c>picture_output_folder</c> from VRChat's config.json when it is set,
    /// otherwise <c>Pictures\VRChat</c>.
    /// </summary>
    public static string ResolvePictureFolder(string configJsonPath, string picturesRoot)
    {
        var custom = ReadPictureOutputFolder(configJsonPath);
        if (!string.IsNullOrWhiteSpace(custom))
        {
            // VRChat creates a "VRChat" folder inside the configured location.
            var nested = Path.Combine(custom, "VRChat");
            return Directory.Exists(nested) ? nested : custom;
        }

        return Path.Combine(picturesRoot, "VRChat");
    }

    private static string? ReadPictureOutputFolder(string configJsonPath)
    {
        try
        {
            if (!File.Exists(configJsonPath))
            {
                return null;
            }

            using var doc = JsonDocument.Parse(
                File.ReadAllText(configJsonPath),
                new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });

            return doc.RootElement.ValueKind == JsonValueKind.Object
                   && doc.RootElement.TryGetProperty("picture_output_folder", out var value)
                   && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
