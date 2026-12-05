using TrueFrame.Core.Diagnostics;

namespace TrueFrame.Core.Tests;

// The log keeps its settings in one place, so these tests must not run side by side.
[Collection("Log")]
public class LogTests
{
    [Fact]
    public void Minimal_build_writes_errors_only_and_masks_paths()
    {
        using var temp = new TempFolder();
        var file = Path.Combine(temp.Path, "log.txt");
        Log.Open(file, LogDetail.Minimal);

        Log.Info("opened " + Log.Path(@"D:\Photos\VRChat_2026-12-05.png"));
        Log.Error("could not read", new IOException(@"Could not find file 'D:\Photos\secret name.png'."));

        var text = File.ReadAllText(file);
        Assert.DoesNotContain("opened", text);
        Assert.Contains("ERROR could not read", text);
        Assert.DoesNotContain("secret", text);
        Assert.DoesNotContain("Photos", text);
        Assert.Contains("<path>", text);
    }

    [Fact]
    public void Full_build_keeps_paths()
    {
        using var temp = new TempFolder();
        var file = Path.Combine(temp.Path, "log.txt");
        Log.Open(file, LogDetail.Full);

        Log.Info("opened " + Log.Path(@"D:\Photos\VRChat_2026-12-05.png") + " in " + Log.Name("Some World"));

        var text = File.ReadAllText(file);
        Assert.Contains(@"D:\Photos\VRChat_2026-12-05.png", text);
        Assert.Contains("Some World", text);
    }

    [Fact]
    public void Masked_build_writes_everything_without_paths_and_names()
    {
        using var temp = new TempFolder();
        var file = Path.Combine(temp.Path, "log.txt");
        Log.Open(file, LogDetail.Masked);

        var first = Log.Path(@"D:\Photos\VRChat_2026-12-05.png");
        Log.Info("opened " + first + " in " + Log.Name("Some World"));
        Log.Info(@"scanning D:\Photos\My Folder");

        var text = File.ReadAllText(file);
        Assert.Contains("opened <path ", text);
        Assert.Contains(".png>", text);
        Assert.DoesNotContain("VRChat_2026", text);
        Assert.DoesNotContain("Some World", text);
        Assert.DoesNotContain("My Folder", text);

        // The same file gets the same code, whatever its casing, and another file a different one.
        Assert.Equal(first, Log.Path(@"d:\photos\vrchat_2026-12-05.PNG"));
        Assert.NotEqual(first, Log.Path(@"D:\Photos\VRChat_2026-12-06.png"));
    }

    [Fact]
    public void MaskText_takes_out_paths_and_the_user_name()
    {
        var text = Log.MaskText($@"at Load() in C:\Users\{Environment.UserName}\src\File.cs:line 12, share \\server\photos\a.png");

        Assert.DoesNotContain("File.cs", text);
        Assert.DoesNotContain("server", text);
        if (Environment.UserName.Length >= 3)
        {
            Assert.DoesNotContain(Environment.UserName, text);
        }

        Assert.StartsWith("at Load() in <path>", text);
    }
}
