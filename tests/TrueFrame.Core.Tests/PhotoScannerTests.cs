using TrueFrame.Core.Photos;

namespace TrueFrame.Core.Tests;

public class PhotoScannerTests
{
    [Fact]
    public void Scan_returns_photos_newest_first_and_skips_excluded_folders()
    {
        using var temp = new TempFolder();
        var older = temp.Touch(@"2026-11\VRChat_2026-11-30_10-00-00.000_1920x1080.png");
        var newer = temp.Touch(@"2026-12\VRChat_2026-12-05_21-03-44.512_3840x2160.png");
        temp.Touch(@"Emoji\VRChat_2026-12-06_00-00-00.000_512x512.png");
        temp.Touch(@"2026-12\notes.txt");

        var photos = PhotoScanner.Scan(temp.Path, ["emoji", "Stickers"]);

        Assert.Equal([newer, older], photos.Select(p => p.Path));
        Assert.Equal(3840, photos[0].Width);
        Assert.Equal(2160, photos[0].Height);
    }

    [Fact]
    public void Scan_supports_non_ascii_folders_and_falls_back_to_file_time()
    {
        using var temp = new TempFolder();
        var path = temp.Touch(@"写真\portrait.JPG");
        var stamp = new DateTime(2025, 3, 29, 12, 0, 0);
        File.SetLastWriteTime(path, stamp);

        var photo = Assert.Single(PhotoScanner.Scan(temp.Path));

        Assert.Equal(stamp, photo.TakenAt);
        Assert.Null(photo.Width);
    }

    [Fact]
    public void A_file_kept_online_only_is_described_without_reading_it()
    {
        using var temp = new TempFolder();
        var path = temp.Touch(@"2026-12\VRChat_2026-12-05_21-03-44.512_3840x2160.png");

        // A PNG head that claims another size than the file name does.
        File.WriteAllBytes(path,
        [
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
            0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R',
            0, 0, 0, 100, 0, 0, 0, 50, 8, 2, 0, 0, 0,
            0, 0, 0, 0,
        ]);
        Assert.Equal(100, PhotoScanner.Describe(path).Width);

        File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.Offline);

        var photo = PhotoScanner.Describe(path);
        Assert.True(PhotoScanner.IsCloudOnly(path));
        Assert.Equal(3840, photo.Width);
        Assert.Equal(new DateTime(2026, 12, 5, 21, 3, 44, 512), photo.TakenAt);
    }

    [Fact]
    public void Scan_of_missing_folder_is_empty()
    {
        Assert.Empty(PhotoScanner.Scan(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))));
    }

    [Fact]
    public void A_file_named_like_an_excluded_folder_is_not_excluded()
    {
        using var temp = new TempFolder();
        var path = temp.Touch("Emoji.png");

        Assert.False(PhotoScanner.IsExcluded(temp.Path, path, ["Emoji.png", "Emoji"]));
    }

    [Fact]
    public async Task Watcher_reports_new_photos()
    {
        using var temp = new TempFolder();
        using var watcher = new PhotoWatcher(temp.Path, ["Emoji"]);
        var added = new TaskCompletionSource<PhotoInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
        watcher.PhotoAdded += (_, photo) => added.TrySetResult(photo);
        watcher.Start();

        temp.Touch(@"Emoji\VRChat_2026-12-05_21-00-00.000_512x512.png");
        var expected = temp.Touch(@"2026-12\VRChat_2026-12-05_21-03-44.512_3840x2160.png");

        var photo = await added.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(expected, photo.Path);
    }

    [Fact]
    public void ListFolderNames_lists_named_folders_at_any_depth_without_date_folders()
    {
        using var temp = new TempFolder();
        temp.Touch(@"2026-12\a.png");
        temp.Touch(@"2019-08-03\e.png");
        temp.Touch(@"Other\2019-08-04\f.png");
        temp.Touch(@"2019-08-0x\g.png");
        temp.Touch(@"Prints\2026-12\b.png");
        temp.Touch(@"2026-11\Edited\c.png");
        temp.Touch(@"Other\Edited\d.png");

        Assert.Equal(["2019-08-0x", "Edited", "Other", "Prints"],PhotoScanner.ListFolderNames(temp.Path));
        Assert.Empty(PhotoScanner.ListFolderNames(Path.Combine(temp.Path, "missing")));
    }
}
