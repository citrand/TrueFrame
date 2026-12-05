using TrueFrame.Core.Spatial;

namespace TrueFrame.Core.Tests;

public class WristTests
{
    [Fact]
    public void Translated_moves_along_the_pose_and_Distance_measures_between_origins()
    {
        float[] controller = [1, 0, 0, 1, 0, 1, 0, 2, 0, 0, 1, 3];
        var moved = OverlayTransforms.Translated(controller, 0, 0.03f, 0.14f);
        Assert.Equal(0f, OverlayTransforms.Distance(moved, [1, 0, 0, 1, 0, 1, 0, 2.03f, 0, 0, 1, 3.14f]), 4);
        Assert.Equal(5f, OverlayTransforms.Distance([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0], [1, 0, 0, 3, 0, 1, 0, 4, 0, 0, 1, 0]), 4);
    }

    [Fact]
    public void Glance_tells_looking_at_the_wrist_from_looking_past_it()
    {
        // A head at eye height looking straight ahead (-Z), and a wrist half a meter in front of it.
        float[] head = [1, 0, 0, 0, 0, 1, 0, 1.6f, 0, 0, 1, 0];
        float[] ahead = [1, 0, 0, 0, 0, 1, 0, 1.6f, 0, 0, 1, -0.5f];
        float[] low = [1, 0, 0, 0, 0, 1, 0, 0.9f, 0, 0, 1, -0.2f];

        // Raised in front of the eyes with its face turned to them.
        OverlayTransforms.Glance(head, ahead, 0, 0, 1, out var gaze, out var facing);
        Assert.Equal(1f, gaze, 4);
        Assert.Equal(1f, facing, 4);

        // Same place, face turned up: seen edge-on.
        OverlayTransforms.Glance(head, ahead, 0, 1, 0, out _, out facing);
        Assert.Equal(0f, facing, 4);

        // Hanging at the hip: the face points up at the head, but the eyes look past it.
        OverlayTransforms.Glance(head, low, 0, 1, 0, out gaze, out facing);
        Assert.True(gaze < 0.4f);
        Assert.True(facing > 0.9f);
    }

    [Fact]
    public void FacingFrom_turns_the_panel_like_the_head_and_moves_it_to_the_viewer()
    {
        // Device turned a quarter around the vertical axis (its -Z points along +X), at the origin.
        float[] device = [0, 0, -1, 0, 0, 1, 0, 0, 1, 0, 0, 0];
        float[] head = [1, 0, 0, 0, 0, 1, 0, 0.3f, 0, 0, 1, 1];

        var relative = OverlayTransforms.FacingFrom(device, head, 0.02f, -0.03f, 0.1f, 0.05f);

        // device * relative gives the panel in the room: rotation equal to the head's.
        for (var row = 0; row < 3; row++)
        {
            for (var column = 0; column < 3; column++)
            {
                var value = device[row * 4] * relative[column] + device[row * 4 + 1] * relative[4 + column] + device[row * 4 + 2] * relative[8 + column];
                Assert.Equal(head[row * 4 + column], value, 4);
            }
        }

        var spot = OverlayTransforms.Translated(device, 0.02f, -0.03f, 0.1f);
        var placed = OverlayTransforms.Translated(device, relative[3], relative[7], relative[11]);
        Assert.Equal(0.05f, OverlayTransforms.Distance(spot, placed), 4);
        Assert.True(OverlayTransforms.Distance(placed, head) < OverlayTransforms.Distance(spot, head));
    }
}
