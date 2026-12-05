namespace TrueFrame.Core.Photos;

/// <summary>
/// How a photo is shown: mirrored left to right first when <paramref name="Mirrored"/> is set, then
/// turned clockwise by <paramref name="QuarterTurns"/> (0 to 3) times 90 degrees. Every way of
/// turning and flipping a picture comes down to one of these eight.
/// </summary>
public readonly record struct PhotoOrientation(int QuarterTurns = 0, bool Mirrored = false)
{
    /// <summary>The edges of the picture swap places: it is shown on its side.</summary>
    public bool IsSideways => QuarterTurns % 2 == 1;

    /// <summary>The picture as shown, turned a quarter turn clockwise.</summary>
    public PhotoOrientation RotatedClockwise() => this with { QuarterTurns = (QuarterTurns + 1) % 4 };

    /// <summary>The picture as shown, mirrored left to right.</summary>
    public PhotoOrientation FlippedHorizontally() =>
        // Mirroring a turned picture equals turning the mirrored picture the other way.
        new((4 - QuarterTurns) % 4, !Mirrored);

    /// <summary>The picture as shown, mirrored top to bottom: mirrored left to right and turned half around.</summary>
    public PhotoOrientation FlippedVertically() => new((6 - QuarterTurns) % 4, !Mirrored);
}
