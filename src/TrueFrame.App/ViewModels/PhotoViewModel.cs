using System.Globalization;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrueFrame.App.Services;
using TrueFrame.Core.Photos;

namespace TrueFrame.App.ViewModels;

public partial class PhotoViewModel(PhotoInfo info, Action<PhotoViewModel> select) : ObservableObject
{
    private const int ThumbnailWidth = 320;

    private Bitmap? _thumbnail;
    private CancellationTokenSource? _loading;

    public PhotoInfo Info { get; } = info;

    public string TimeText { get; } = info.TakenAt.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    public string Details { get; } = info.Width is { } w && info.Height is { } h
        ? $"{info.TakenAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}  ·  {w} × {h}"
        : info.TakenAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>World the photo was taken in; empty when the file does not say.</summary>
    public string World { get; } = info.World ?? string.Empty;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>Loaded on first access, so only thumbnails that are scrolled into view cost anything.</summary>
    public Bitmap? Thumbnail
    {
        get
        {
            if (_thumbnail is null && _loading is null)
            {
                _ = LoadThumbnailAsync();
            }

            return _thumbnail;
        }
    }

    [RelayCommand]
    private void Select() => select(this);

    /// <summary>Frees the thumbnail; it is loaded again the next time it is displayed.</summary>
    public void ReleaseThumbnail()
    {
        _loading?.Cancel();
        _loading = null;
        if (_thumbnail is not null)
        {
            var old = _thumbnail;
            _thumbnail = null;
            OnPropertyChanged(nameof(Thumbnail));
            old.Dispose();
        }
    }

    private async Task LoadThumbnailAsync()
    {
        var cts = new CancellationTokenSource();
        _loading = cts;
        var bitmap = await ImageLoader.LoadThumbnailAsync(Info.Path, ThumbnailWidth, cts.Token);

        if (!ReferenceEquals(_loading, cts))
        {
            bitmap?.Dispose();
            return;
        }

        // Keep _loading set even when decoding failed so a broken file is not retried on every access.
        if (bitmap is not null)
        {
            _thumbnail = bitmap;
            OnPropertyChanged(nameof(Thumbnail));
        }
    }
}
