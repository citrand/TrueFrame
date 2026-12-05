namespace TrueFrame.Core.Spatial;

/// <summary>
/// Builds overlay transforms as row-major 3x4 matrices (the layout of OpenVR's HmdMatrix34_t).
/// OpenVR uses a right-handed space: +X right, +Y up, -Z forward. An overlay is visible from its +Z side.
/// </summary>
public static class OverlayTransforms
{
    /// <summary>
    /// Moves a pose along its own axes: <paramref name="right"/> along the panel's X axis,
    /// <paramref name="up"/> along its Y axis and <paramref name="toward"/> along its Z axis,
    /// which points out of the panel's visible side, toward the viewer. The orientation is kept.
    /// </summary>
    public static float[] Translated(ReadOnlySpan<float> pose, float right, float up, float toward)
    {
        RequireMatrix(pose, nameof(pose));
        var result = pose.ToArray();
        for (var row = 0; row < 3; row++)
        {
            var i = row * 4;
            result[i + 3] += pose[i] * right + pose[i + 1] * up + pose[i + 2] * toward;
        }

        return result;
    }

    /// <summary>Distance in meters between the origins of two poses.</summary>
    public static float Distance(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        RequireMatrix(a, nameof(a));
        RequireMatrix(b, nameof(b));
        float dx = a[3] - b[3], dy = a[7] - b[7], dz = a[11] - b[11];
        return MathF.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    /// <summary>
    /// Transform in tracking space that puts an upright panel <paramref name="distanceMeters"/> in front of
    /// the headset, at eye height, facing the headset. Only the yaw of the headset is used.
    /// </summary>
    /// <param name="hmdPose">Row-major 3x4 device-to-absolute pose of the headset.</param>
    public static float[] InFrontOf(ReadOnlySpan<float> hmdPose, float distanceMeters)
    {
        RequireMatrix(hmdPose, nameof(hmdPose));

        // Forward is the negated third column, flattened onto the floor plane.
        var fx = -hmdPose[2];
        var fz = -hmdPose[10];
        var length = MathF.Sqrt(fx * fx + fz * fz);
        if (length < 1e-4f)
        {
            // Looking straight up or down: fall back to the headset's up vector projected on the floor.
            fx = hmdPose[1];
            fz = hmdPose[9];
            length = MathF.Sqrt(fx * fx + fz * fz);
            if (length < 1e-4f)
            {
                fx = 0;
                fz = -1;
                length = 1;
            }
        }

        fx /= length;
        fz /= length;

        var px = hmdPose[3] + fx * distanceMeters;
        var py = hmdPose[7];
        var pz = hmdPose[11] + fz * distanceMeters;

        // Panel basis: Z points back at the user, Y is up, X = Y x Z.
        var zx = -fx;
        var zz = -fz;
        var xx = zz;
        var xz = -zx;

        return
        [
            xx, 0, zx, px,
            0, 1, 0, py,
            xz, 0, zz, pz,
        ];
    }

    /// <summary>
    /// Where a device hits the plane of a panel, in metres right of and above the panel's centre.
    /// <paramref name="direction"/> is the way the device points, in its own axes (straight ahead is
    /// 0, 0, -1). False when it points away from the panel or at its back.
    /// </summary>
    public static bool TryPointAt(ReadOnlySpan<float> pointer, ReadOnlySpan<float> direction, ReadOnlySpan<float> panel, out float x, out float y) =>
        TryPointAt(pointer, direction, panel, out x, out y, out _);

    /// <summary>As above, and also how far from the device the plane is hit, in meters.</summary>
    public static bool TryPointAt(ReadOnlySpan<float> pointer, ReadOnlySpan<float> direction, ReadOnlySpan<float> panel, out float x, out float y, out float distance)
    {
        RequireMatrix(pointer, nameof(pointer));
        RequireMatrix(panel, nameof(panel));
        x = y = distance = 0;

        var dx = pointer[0] * direction[0] + pointer[1] * direction[1] + pointer[2] * direction[2];
        var dy = pointer[4] * direction[0] + pointer[5] * direction[1] + pointer[6] * direction[2];
        var dz = pointer[8] * direction[0] + pointer[9] * direction[1] + pointer[10] * direction[2];
        float nx = panel[2], ny = panel[6], nz = panel[10];
        float ox = panel[3] - pointer[3], oy = panel[7] - pointer[7], oz = panel[11] - pointer[11];

        var facing = dx * nx + dy * ny + dz * nz;
        if (facing > -1e-4f)
        {
            return false;
        }

        var along = (ox * nx + oy * ny + oz * nz) / facing;
        if (along <= 0)
        {
            return false;
        }

        // The direction is a unit vector, so this is the distance.
        distance = along;
        float hx = dx * along - ox, hy = dy * along - oy, hz = dz * along - oz;
        x = hx * panel[0] + hy * panel[4] + hz * panel[8];
        y = hx * panel[1] + hy * panel[5] + hz * panel[9];
        return true;
    }

    /// <summary>
    /// How directly the head looks at a spot, and how directly a surface at that spot faces the head.
    /// Both are cosines: 1 is straight on, 0 is edge-on, negative is facing away. The normal is the
    /// direction the surface faces, in tracking space.
    /// </summary>
    public static void Glance(ReadOnlySpan<float> head, ReadOnlySpan<float> spot, float normalX, float normalY, float normalZ, out float gaze, out float facing)
    {
        RequireMatrix(head, nameof(head));
        RequireMatrix(spot, nameof(spot));
        float vx = spot[3] - head[3], vy = spot[7] - head[7], vz = spot[11] - head[11];
        var length = MathF.Sqrt(vx * vx + vy * vy + vz * vz);
        if (length < 1e-6f)
        {
            gaze = facing = 1;
            return;
        }

        vx /= length;
        vy /= length;
        vz /= length;
        gaze = -(head[2] * vx + head[6] * vy + head[10] * vz);
        facing = -(normalX * vx + normalY * vy + normalZ * vz);
    }

    /// <summary>
    /// A transform relative to <paramref name="device"/> for a panel that sits at the given place in the
    /// device's own axes (<paramref name="behind"/> is back along the device), moved <paramref name="toward"/> meters to the viewer, and is
    /// turned the way <paramref name="head"/> is, so that it faces the viewer whichever way the device
    /// is held.
    /// </summary>
    public static float[] FacingFrom(ReadOnlySpan<float> device, ReadOnlySpan<float> head, float right, float up, float behind, float toward)
    {
        RequireMatrix(device, nameof(device));
        RequireMatrix(head, nameof(head));
        var spot = Translated(device, right, up, behind);
        var direction = DirectionTo(spot, head);
        var result = new float[12];
        for (var row = 0; row < 3; row++)
        {
            for (var column = 0; column < 3; column++)
            {
                // The device's rotation undone, then the head's applied.
                result[row * 4 + column] =
                    device[row] * head[column] + device[4 + row] * head[4 + column] + device[8 + row] * head[8 + column];
            }
        }

        result[3] = right + direction[0] * toward;
        result[7] = up + direction[1] * toward;
        result[11] = behind + direction[2] * toward;
        return result;
    }

    /// <summary>
    /// A transform relative to a device for a thin strip that leaves the device along
    /// <paramref name="direction"/> (in the device's own axes), from <paramref name="start"/> meters
    /// out and <paramref name="length"/> meters long, turned about its length to face
    /// <paramref name="head"/>. The strip's X axis runs along the direction.
    /// </summary>
    public static float[] BeamFrom(ReadOnlySpan<float> device, ReadOnlySpan<float> head, ReadOnlySpan<float> direction, float start, float length)
    {
        RequireMatrix(device, nameof(device));
        RequireMatrix(head, nameof(head));
        float dx = direction[0], dy = direction[1], dz = direction[2];
        var middle = start + length / 2;
        float cx = dx * middle, cy = dy * middle, cz = dz * middle;

        // To the head, in the device's own axes, from the middle of the strip.
        var toHead = DirectionTo(Translated(device, cx, cy, cz), head);

        // Y lies across the strip and across the line of sight; Z then points at the viewer.
        float yx = toHead[1] * dz - toHead[2] * dy, yy = toHead[2] * dx - toHead[0] * dz, yz = toHead[0] * dy - toHead[1] * dx;
        var size = MathF.Sqrt(yx * yx + yy * yy + yz * yz);
        if (size < 1e-4f)
        {
            // Looking straight along the strip: any side will do.
            (yx, yy, yz, size) = (0, 1, 0, 1);
        }

        yx /= size;
        yy /= size;
        yz /= size;
        float zx = dy * yz - dz * yy, zy = dz * yx - dx * yz, zz = dx * yy - dy * yx;
        return
        [
            dx, yx, zx, cx,
            dy, yy, zy, cy,
            dz, yz, zz, cz,
        ];
    }

    /// <summary>The unit direction from a device to the origin of <paramref name="target"/>, in the device's own axes.</summary>
    public static float[] DirectionTo(ReadOnlySpan<float> pointer, ReadOnlySpan<float> target)
    {
        RequireMatrix(pointer, nameof(pointer));
        RequireMatrix(target, nameof(target));
        float vx = target[3] - pointer[3], vy = target[7] - pointer[7], vz = target[11] - pointer[11];
        var x = pointer[0] * vx + pointer[4] * vy + pointer[8] * vz;
        var y = pointer[1] * vx + pointer[5] * vy + pointer[9] * vz;
        var z = pointer[2] * vx + pointer[6] * vy + pointer[10] * vz;
        var length = MathF.Sqrt(x * x + y * y + z * z);
        return length < 1e-6f ? [0, 0, -1] : [x / length, y / length, z / length];
    }

    private static void RequireMatrix(ReadOnlySpan<float> matrix, string name)
    {
        if (matrix.Length != 12)
        {
            throw new ArgumentException("A 3x4 matrix has 12 elements.", name);
        }
    }
}
