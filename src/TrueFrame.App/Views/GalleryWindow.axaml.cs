using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using FluentAvalonia.UI.Controls;
using TrueFrame.App.ViewModels;

namespace TrueFrame.App.Views;

public partial class GalleryWindow : Window
{
    private GalleryViewModel? _viewModel;
    private readonly EdgeBounce _bounce;

    /// <summary>Advances the animation of the list; called once per frame.</summary>
    public void Advance(double seconds) => _bounce.Advance(seconds);

    public GalleryWindow()
    {
        InitializeComponent();
        _bounce = new EdgeBounce(GalleryScroll);
        DataContextChanged += (_, _) =>
        {
            if (_viewModel is not null)
            {
                _viewModel.PropertyChanged -= OnViewModelChanged;
            }

            _viewModel = DataContext as GalleryViewModel;
            if (_viewModel is not null)
            {
                _viewModel.PropertyChanged += OnViewModelChanged;
            }
        };
    }

    /// <summary>Scroll position of the thumbnails, for diagnostics.</summary>
    public string DescribeScroll() =>
        $"photos {GalleryScroll.Offset.Y:0}/{GalleryScroll.Extent.Height - GalleryScroll.Viewport.Height:0}, pull {_bounce.Pull:0}";

    private void OnThumbPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { DataContext: PhotoViewModel photo })
        {
            photo.SelectCommand.Execute(null);
            e.Handled = true;
        }
    }

    /// <summary>A cell scrolled far enough away to be recycled, so its thumbnail can be freed.</summary>
    private void OnThumbCleared(FAItemsRepeater sender, FAItemsRepeaterElementClearingEventArgs args)
    {
        if (args.Element.DataContext is PhotoViewModel photo)
        {
            photo.ReleaseThumbnail();
        }
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GalleryViewModel.SelectedDay))
        {
            GalleryScroll.Offset = default;
        }
        else if (e.PropertyName == nameof(GalleryViewModel.SelectedPhoto))
        {
            // Wait for the layout of a day that was just switched to.
            Dispatcher.UIThread.Post(ScrollSelectedIntoView, DispatcherPriority.Background);
        }
    }

    /// <summary>Keeps the open photo's thumbnail on screen when stepping with Older / Newer or Latest photo.</summary>
    private void ScrollSelectedIntoView()
    {
        if (_viewModel is not { SelectedPhoto: { } photo, SelectedDay: { } day })
        {
            return;
        }

        var index = day.Photos.IndexOf(photo);
        if (index >= 0)
        {
            ThumbRepeater.GetOrCreateElement(index).BringIntoView();
        }
    }
}
