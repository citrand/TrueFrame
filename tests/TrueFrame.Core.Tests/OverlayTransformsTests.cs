using TrueFrame.Core.Spatial;

namespace TrueFrame.Core.Tests;

public class OverlayTransformsTests
{
    private static readonly float[] Identity = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0];

    [Fact]
    public void In_front_of_a_forward_facing_headset()
    {
        float[] hmd = [1, 0, 0, 0.5f, 0, 1, 0, 1.6f, 0, 0, 1, 0.25f];

        var m = OverlayTransforms.InFrontOf(hmd, 1.5f);

        AssertClose([1, 0, 0, 0.5f, 0, 1, 0, 1.6f, 0, 0, 1, -1.25f], m);
    }

    [Fact]
    public void In_front_of_a_headset_turned_right_faces_back_at_the_user()
    {
        // Yaw -90 degrees: forward (-Z) becomes +X.
        float[] hmd = [0, 0, -1, 0, 0, 1, 0, 1.6f, 1, 0, 0, 0];

        var m = OverlayTransforms.InFrontOf(hmd, 2f);

        // Position 2 m along +X; panel normal (third column) points to -X, toward the user.
        Assert.Equal(2f, m[3], 4);
        Assert.Equal(1.6f, m[7], 4);
        Assert.Equal(0f, m[11], 4);
        Assert.Equal(-1f, m[2], 4);
        Assert.Equal(0f, m[10], 4);
    }

    [Fact]
    public void Pitch_is_ignored_and_looking_straight_down_still_gives_a_valid_basis()
    {
        // Pitch -90 degrees (looking at the floor): forward = -Y, up = -Z.
        float[] hmd = [1, 0, 0, 0, 0, 0, 1, 1.6f, 0, -1, 0, 0];

        var m = OverlayTransforms.InFrontOf(hmd, 1f);

        Assert.Equal(1.6f, m[7], 4);
        var normalLength = MathF.Sqrt(m[2] * m[2] + m[6] * m[6] + m[10] * m[10]);
        Assert.Equal(1f, normalLength, 4);
        Assert.Equal(0f, m[6], 4);
    }

    [Fact]
    public void Translated_moves_along_the_panels_own_axes_and_keeps_orientation()
    {
        // Panel turned so that its visible side (+Z) points along world +X.
        float[] pose = [0, 0, 1, 1, 0, 1, 0, 1.5f, -1, 0, 0, -2];

        var m = OverlayTransforms.Translated(pose, right: 0.5f, up: -0.25f, toward: 0.3f);

        // Toward the viewer = world +X, up = world +Y, right = world -Z.
        AssertClose([0, 0, 1, 1.3f, 0, 1, 0, 1.25f, -1, 0, 0, -2.5f], m);
    }

    [Fact]
    public void Rejects_wrong_matrix_size()
    {
        Assert.Throws<ArgumentException>(() => OverlayTransforms.InFrontOf(new float[9], 1f));
        Assert.Throws<ArgumentException>(() => OverlayTransforms.Translated(new float[16], 0, 0, 1));
        _ = OverlayTransforms.InFrontOf(Identity, 1f);
    }

    private static void AssertClose(float[] expected, float[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i], actual[i], 4);
        }
    }

    [Fact]
    public void TryPointAt_gives_the_offset_from_the_panel_centre()
    {
        // A panel 2 m in front (at z = -2) facing the user, and a controller at the origin.
        float[] panel = [1, 0, 0, 0.5f, 0, 1, 0, 1, 0, 0, 1, -2];
        float[] straight = [1, 0, 0, 0, 0, 1, 0, 1.2f, 0, 0, 1, 0];
        float[] ahead = [0, 0, -1];

        Assert.True(OverlayTransforms.TryPointAt(straight, ahead, panel, out var x, out var y));
        Assert.Equal(-0.5f, x, 4);
        Assert.Equal(0.2f, y, 4);

        // Turned around, it points away; from behind the panel, it sees the back.
        float[] away = [-1, 0, 0, 0, 0, 1, 0, 1.2f, 0, 0, -1, 0];
        float[] behind = [-1, 0, 0, 0, 0, 1, 0, 1.2f, 0, 0, -1, -4];
        Assert.False(OverlayTransforms.TryPointAt(away, ahead, panel, out _, out _));
        Assert.False(OverlayTransforms.TryPointAt(behind, ahead, panel, out _, out _));

        // A laser that leaves the controller at an angle: learned from where it lands, it hits there.
        var tilted = OverlayTransforms.DirectionTo(away, panel);
        Assert.True(OverlayTransforms.TryPointAt(away, tilted, panel, out x, out y));
        Assert.Equal(0f, x, 4);
        Assert.Equal(0f, y, 4);
    }
}
