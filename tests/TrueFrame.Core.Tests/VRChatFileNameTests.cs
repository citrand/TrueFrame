using TrueFrame.Core.Photos;

namespace TrueFrame.Core.Tests;

public class VRChatFileNameTests
{
    [Theory]
    [InlineData("VRChat_2026-12-05_21-03-44.512_3840x2160.png")]
    [InlineData("VRChat_3840x2160_2026-12-05_21-03-44.512.png")]
    public void Parses_current_and_legacy_formats(string name)
    {
        Assert.True(VRChatFileName.TryParseTimestamp(name, out var takenAt));
        Assert.Equal(new DateTime(2026, 12, 5, 21, 3, 44, 512), takenAt);

        Assert.True(VRChatFileName.TryParseResolution(name, out var w, out var h));
        Assert.Equal((3840, 2160), (w, h));
    }

    [Fact]
    public void Parses_timestamp_without_milliseconds()
    {
        Assert.True(VRChatFileName.TryParseTimestamp("VRChat_2024-01-02_03-04-05_1920x1080.png", out var takenAt));
        Assert.Equal(new DateTime(2024, 1, 2, 3, 4, 5), takenAt);
    }

    [Theory]
    [InlineData("holiday.png")]
    [InlineData("profile_20250325.png")]
    [InlineData("VRChat_2026-13-45_99-99-99.000_1x1.png")]
    public void Rejects_names_without_a_valid_timestamp(string name)
    {
        Assert.False(VRChatFileName.TryParseTimestamp(name, out _));
    }

    [Fact]
    public void Rejects_names_without_resolution()
    {
        Assert.False(VRChatFileName.TryParseResolution("holiday.png", out _, out _));
    }
}
