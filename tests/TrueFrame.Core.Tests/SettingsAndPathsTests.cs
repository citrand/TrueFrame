using TrueFrame.Core.Settings;
using TrueFrame.Core.VRChat;

namespace TrueFrame.Core.Tests;

public class SettingsAndPathsTests
{
    [Fact]
    public void Settings_round_trip()
    {
        using var temp = new TempFolder();
        var store = new SettingsStore(Path.Combine(temp.Path, "nested", "settings.json"));

        store.Save(new AppSettings
        {
            PhotoFolder = @"D:\Photos",
            ViewerSizeMeters = 0.8,
            AutoOpenNewPhotos = false,
        });
        var loaded = store.Load();

        Assert.Equal(@"D:\Photos", loaded.PhotoFolder);
        Assert.Equal(0.8, loaded.ViewerSizeMeters);
        Assert.False(loaded.AutoOpenNewPhotos);
    }

    [Fact]
    public void Broken_or_out_of_range_settings_fall_back_to_safe_values()
    {
        using var temp = new TempFolder();
        var broken = new SettingsStore(temp.Touch("broken.json", "{ not json"));
        Assert.True(broken.Load().AutoOpenNewPhotos);

        var wild = new SettingsStore(temp.Touch("wild.json", """{ "ViewerSizeMeters": 500, "ViewerDistanceMeters": 0, "ViewerFrameMeters": 9, "GalleryGlassBrightness": -1 }"""));
        var loaded = wild.Load();
        Assert.Equal(4.0, loaded.ViewerSizeMeters);
        Assert.Equal(0.15, loaded.ViewerDistanceMeters);
        Assert.Equal(2.0, loaded.ViewerFrameMeters);
        Assert.Equal(0, loaded.GalleryGlassBrightness);
    }

    [Fact]
    public void Picture_folder_defaults_to_pictures_vrchat()
    {
        using var temp = new TempFolder();

        var folder = VRChatPaths.ResolvePictureFolder(Path.Combine(temp.Path, "missing.json"), temp.Path);

        Assert.Equal(Path.Combine(temp.Path, "VRChat"), folder);
    }

    [Fact]
    public void Picture_folder_honors_vrchat_config()
    {
        using var temp = new TempFolder();
        var custom = Path.Combine(temp.Path, "custom");
        Directory.CreateDirectory(custom);
        var config = temp.Touch("config.json", $$"""{ "picture_output_folder": "{{custom.Replace(@"\", @"\\")}}" }""");

        Assert.Equal(custom, VRChatPaths.ResolvePictureFolder(config, temp.Path));

        Directory.CreateDirectory(Path.Combine(custom, "VRChat"));
        Assert.Equal(Path.Combine(custom, "VRChat"), VRChatPaths.ResolvePictureFolder(config, temp.Path));
    }
}
