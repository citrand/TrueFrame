using Avalonia.Controls;
using Avalonia.Input;
using TrueFrame.App.ViewModels;

namespace TrueFrame.App.Views;

public partial class DayListWindow : Window
{
    private readonly EdgeBounce _bounce;

    public DayListWindow()
    {
        InitializeComponent();
        _bounce = new EdgeBounce(DayList);
    }

    /// <summary>Advances the animation of the list; called once per frame.</summary>
    public void Advance(double seconds) => _bounce.Advance(seconds);

    /// <summary>Scroll position of the list, for diagnostics.</summary>
    public string DescribeScroll() =>
        $"days {DayList.Offset.Y:0}/{DayList.Extent.Height - DayList.Viewport.Height:0}, pull {_bounce.Pull:0}";

    private void OnDayPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { DataContext: DayGroupViewModel day } && DataContext is GalleryViewModel viewModel)
        {
            viewModel.SelectedDay = day;
            e.Handled = true;
        }
    }
}
