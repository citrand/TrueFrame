using TrueFrame.Core.Photos;

namespace TrueFrame.Core.Tests;

public class PhotoOrientationTests
{
    /// <summary>
    /// Where the four corners of a picture end up, to check an orientation against plain geometry:
    /// the corners are named by where they start (0 top left, 1 top right, 2 bottom right, 3 bottom
    /// left) and listed in that order of places.
    /// </summary>
    private static int[] Corners(PhotoOrientation orientation)
    {
        int[] corners = [0, 1, 2, 3];
        if (orientation.Mirrored)
        {
            corners = MirrorLeftRight(corners);
        }

        for (var turn = 0; turn < orientation.QuarterTurns; turn++)
        {
            corners = TurnClockwise(corners);
        }

        return corners;
    }

    private static int[] MirrorLeftRight(int[] c) => [c[1], c[0], c[3], c[2]];

    private static int[] MirrorTopBottom(int[] c) => [c[3], c[2], c[1], c[0]];

    // What was at the bottom left comes to the top left, and so on around.
    private static int[] TurnClockwise(int[] c) => [c[3], c[0], c[1], c[2]];

    [Fact]
    public void Each_step_does_to_the_shown_picture_what_its_name_says()
    {
        for (var turns = 0; turns < 4; turns++)
        {
            foreach (var mirrored in new[] { false, true })
            {
                var orientation = new PhotoOrientation(turns, mirrored);
                var shown = Corners(orientation);

                Assert.Equal(TurnClockwise(shown), Corners(orientation.RotatedClockwise()));
                Assert.Equal(MirrorLeftRight(shown), Corners(orientation.FlippedHorizontally()));
                Assert.Equal(MirrorTopBottom(shown), Corners(orientation.FlippedVertically()));
            }
        }
    }

    [Fact]
    public void Flipping_twice_and_turning_four_times_give_the_picture_back()
    {
        var start = new PhotoOrientation(1, true);

        Assert.Equal(start, start.FlippedHorizontally().FlippedHorizontally());
        Assert.Equal(start, start.FlippedVertically().FlippedVertically());
        Assert.Equal(start, start.RotatedClockwise().RotatedClockwise().RotatedClockwise().RotatedClockwise());
        Assert.True(start.IsSideways);
        Assert.False(start.RotatedClockwise().IsSideways);
    }
}
