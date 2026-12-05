namespace TrueFrame.Overlay;

public enum OverlayInputKind
{
    Move,
    Down,
    Up,
    Scroll,

    /// <summary>The laser pointer left the overlay.</summary>
    Leave,
}

/// <summary>
/// Laser-pointer input on an overlay. <see cref="X"/> and <see cref="Y"/> are texture pixels with the
/// origin in the top-left corner; scroll deltas are in wheel notches (positive Y scrolls up).
/// </summary>
public readonly record struct OverlayInput(OverlayInputKind Kind, float X, float Y, float ScrollX = 0, float ScrollY = 0);
