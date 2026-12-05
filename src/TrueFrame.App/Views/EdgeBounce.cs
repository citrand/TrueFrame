using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace TrueFrame.App.Views;

/// <summary>
/// Lets the content of a scroll viewer be pulled a little past its first and last row and spring back.
/// Without it a list simply stops dead at its ends, which in VR looks as if the panel had frozen.
/// </summary>
internal sealed class EdgeBounce
{
    /// <summary>How far the content can be pulled, in pixels.</summary>
    private const double Limit = 90;

    /// <summary>Time constant of the spring back, in seconds.</summary>
    private const double SpringSeconds = 0.09;

    /// <summary>Pixels scrolled per wheel notch, as in the scroll viewer itself.</summary>
    private const double PixelsPerNotch = 50;

    private readonly ScrollViewer _scroll;
    private readonly TranslateTransform _shift = new();
    private double _pull;

    public EdgeBounce(ScrollViewer scroll)
    {
        _scroll = scroll;
        scroll.AddHandler(InputElement.PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel);
    }

    /// <summary>Pixels the content is currently pulled; positive is downwards.</summary>
    public double Pull => _pull;

    /// <summary>Lets the content spring back; call once per frame with the time since the last call.</summary>
    public void Advance(double seconds)
    {
        if (_pull == 0)
        {
            return;
        }

        _pull *= Math.Exp(-seconds / SpringSeconds);
        if (Math.Abs(_pull) < 0.3)
        {
            _pull = 0;
        }

        Apply();
    }

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        var move = e.Delta.Y * PixelsPerNotch;
        if (move == 0)
        {
            return;
        }

        if (_pull != 0 && Math.Sign(move) != Math.Sign(_pull))
        {
            // Scrolling back towards the content first takes up the pull.
            var rest = _pull + move;
            _pull = Math.Sign(rest) == Math.Sign(_pull) ? rest : 0;
            e.Handled = true;
            Apply();
            return;
        }

        var max = Math.Max(0, _scroll.Extent.Height - _scroll.Viewport.Height);
        var atStart = _scroll.Offset.Y <= 0.5;
        var atEnd = _scroll.Offset.Y >= max - 0.5;
        if ((move > 0 && atStart) || (move < 0 && atEnd))
        {
            // The further it is pulled, the harder it gets.
            var slack = 1 - Math.Abs(_pull) / Limit;
            _pull = Math.Clamp(_pull + move * slack * slack, -Limit, Limit);
            Apply();
        }
    }

    private void Apply()
    {
        if (_scroll.Content is Visual content)
        {
            if (!ReferenceEquals(content.RenderTransform, _shift))
            {
                content.RenderTransform = _shift;
            }

            _shift.Y = _pull;
        }
    }
}
