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

    /// <summary>
    /// How far the enlarged photo is turned, in quarter turns clockwise (0 to 3). Kept while
    /// TrueFrame runs, so a photo that was turned is still turned when it is opened again.
    /// </summary>
    public int QuarterTurns { get; set; }

    /// <summary>The thumbnail has been on its way for a moment; shown as a mark in the empty cell.</summary>
    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    /// <summary>The thumbnail could not be made, for example because the file could not be downloaded.</summary>
    [ObservableProperty]
    public partial bool IsFailed { get; set; }

    /// <summary>The file is kept online only (OneDrive and the like): reading it downloads it first.</summary>
    [ObservableProperty]
    public partial bool IsCloudOnly { get; set; } = info.CloudOnly;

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
        IsLoading = false;
        IsFailed = false;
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
        _ = ShowLoadingAfterAMomentAsync(cts);
        _ = UpdateCloudOnlyAsync(cts);
        var bitmap = await ImageLoader.LoadThumbnailAsync(Info.Path, ThumbnailWidth, cts.Token);

        if (!ReferenceEquals(_loading, cts))
        {
            bitmap?.Dispose();
            return;
        }

        // Keep _loading set even when decoding failed so a broken file is not retried on every access.
        IsLoading = false;
        if (bitmap is not null)
        {
            _thumbnail = bitmap;
            OnPropertyChanged(nameof(Thumbnail));
        }
        else
        {
            IsFailed = true;
        }

        // Making the thumbnail downloaded the file, unless the thumbnail came from the cache.
        await UpdateCloudOnlyAsync(cts);
    }

    /// <summary>
    /// A thumbnail from the cache is there within a frame or two. The mark only shows for the ones
    /// that take longer, so that scrolling does not make every cell blink.
    /// </summary>
    private async Task ShowLoadingAfterAMomentAsync(CancellationTokenSource cts)
    {
        await Task.Delay(300);
        if (ReferenceEquals(_loading, cts) && _thumbnail is null && !IsFailed)
        {
            IsLoading = true;
        }
    }

    private async Task UpdateCloudOnlyAsync(CancellationTokenSource cts)
    {
        var cloudOnly = await Task.Run(() => PhotoScanner.IsCloudOnly(Info.Path));
        if (ReferenceEquals(_loading, cts))
        {
            IsCloudOnly = cloudOnly;
        }
    }
}
