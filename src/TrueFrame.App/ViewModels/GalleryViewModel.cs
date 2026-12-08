using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrueFrame.Core.Diagnostics;
using TrueFrame.Core.Photos;
using TrueFrame.Core.Settings;
using TrueFrame.Core.VRChat;

namespace TrueFrame.App.ViewModels;

/// <summary>
/// State of the in-VR gallery. <see cref="SelectedPhoto"/> is the photo shown in the enlarged viewer;
/// null means the viewer is closed.
/// </summary>
public partial class GalleryViewModel : ObservableObject, IDisposable
{
    private readonly SettingsStore _store = new(SettingsStore.DefaultPath);
    private readonly AppSettings _settings;
    private readonly DispatcherTimer _saveTimer;

    /// <summary>Every photo, newest first. Navigation walks this list across day boundaries.</summary>
    private readonly List<PhotoViewModel> _all = [];
    private readonly Dictionary<string, PhotoViewModel> _byPath = new(StringComparer.OrdinalIgnoreCase);

    private PhotoWatcher? _watcher;
    private int _scanVersion;
    private bool _disposed;

    public GalleryViewModel()
    {
        _settings = _store.Load();

        ViewerSizeMeters = _settings.ViewerSizeMeters;
        ViewerDistanceMeters = _settings.ViewerDistanceMeters;
        ViewerFrameMeters = _settings.ViewerFrameMeters;
        ViewerFrameDarkness = _settings.ViewerFrameDarkness;
        GalleryHeightMeters = _settings.GalleryHeightMeters;
        ViewerHeightMeters = _settings.ViewerHeightMeters;
        ViewerDimEverything = _settings.ViewerDimEverything;
        GalleryGlassBrightness = _settings.GalleryGlassBrightness;
        WristAngleDegrees = _settings.WristAngleDegrees;
        WristToleranceDegrees = _settings.WristToleranceDegrees;
        WristBrightness = _settings.WristBrightness;
        WristOffsetX = _settings.WristOffsetX;
        WristOffsetY = _settings.WristOffsetY;
        WristOffsetZ = _settings.WristOffsetZ;
        AutoOpenNewPhotos = _settings.AutoOpenNewPhotos;
        PhotoFolder = _settings.PhotoFolder ?? VRChatPaths.ResolvePictureFolder();
        LibraryMessage = "Loading photos…";

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            SaveSettings();
        };
    }

    public ObservableCollection<DayGroupViewModel> Days { get; } = [];

    /// <summary>The folder names found below the photo folder, each of which can be left out of the gallery.</summary>
    public ObservableCollection<FolderOptionViewModel> Folders { get; } = [];

    [ObservableProperty]
    public partial DayGroupViewModel? SelectedDay { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsViewerOpen))]
    [NotifyCanExecuteChangedFor(nameof(ShowOlderCommand), nameof(ShowNewerCommand), nameof(CloseViewerCommand), nameof(RotateViewerCommand), nameof(FlipViewerHorizontallyCommand), nameof(FlipViewerVerticallyCommand))]
    public partial PhotoViewModel? SelectedPhoto { get; set; }

    [ObservableProperty]
    public partial bool IsSettingsOpen { get; set; }

    /// <summary>Whether the wrist light is there; its settings are shown only then.</summary>
    [ObservableProperty]
    public partial bool HasWristLight { get; set; } = true;

    /// <summary>The settings of the enlarged photo, shown next to it.</summary>
    [ObservableProperty]
    public partial bool IsViewerSettingsOpen { get; set; }

    /// <summary>The enlarged photo is still being read; the one before it stays on screen meanwhile.</summary>
    [ObservableProperty]
    public partial bool IsViewerLoading { get; set; }

    [ObservableProperty]
    public partial double ViewerHeightMeters { get; set; }

    [ObservableProperty]
    public partial bool ViewerDimEverything { get; set; }

    [ObservableProperty]
    public partial double GalleryGlassBrightness { get; set; }

    [ObservableProperty]
    public partial double WristAngleDegrees { get; set; }

    [ObservableProperty]
    public partial double WristToleranceDegrees { get; set; }

    [ObservableProperty]
    public partial double WristBrightness { get; set; }

    [ObservableProperty]
    public partial double WristOffsetX { get; set; }

    [ObservableProperty]
    public partial double WristOffsetY { get; set; }

    [ObservableProperty]
    public partial double WristOffsetZ { get; set; }

    [ObservableProperty]
    public partial double ViewerSizeMeters { get; set; }

    [ObservableProperty]
    public partial double ViewerDistanceMeters { get; set; }

    [ObservableProperty]
    public partial double ViewerFrameMeters { get; set; }

    [ObservableProperty]
    public partial double ViewerFrameDarkness { get; set; }

    [ObservableProperty]
    public partial double GalleryHeightMeters { get; set; }

    [ObservableProperty]
    public partial bool AutoOpenNewPhotos { get; set; }

    [ObservableProperty]
    public partial string PhotoFolder { get; set; }

    /// <summary>Shown instead of the gallery while it is empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLibraryMessage))]
    public partial string? LibraryMessage { get; set; }

    public bool HasLibraryMessage => !string.IsNullOrEmpty(LibraryMessage);

    public bool IsViewerOpen => SelectedPhoto is not null;

    /// <summary>Laser directions learned in an earlier session (left x y z, right x y z), or null.</summary>
    public double[]? LaserDirections => _settings.LaserDirections;

    /// <summary>The port where WristRig shows and hides the gallery, in the WristRig edition; 0 for none.</summary>
    public int ControlPort => _settings.ControlPort;

    public void Start() => _ = ReloadAsync();

    [RelayCommand]
    private Task RescanAsync() => ReloadAsync();

    [RelayCommand]
    private void ToggleSettings() => IsSettingsOpen = !IsSettingsOpen;

    /// <summary>The user asked to have the gallery moved in front of them.</summary>
    public event Action? RecenterRequested;

    [RelayCommand]
    private void Recenter() => RecenterRequested?.Invoke();

    [RelayCommand(CanExecute = nameof(IsViewerOpen))]
    private void CloseViewer() => Select(null, bringDayIntoView: false);

    [RelayCommand(CanExecute = nameof(CanShowOlder))]
    private void ShowOlder() => SelectAt(IndexOfSelected() + 1);

    [RelayCommand(CanExecute = nameof(CanShowNewer))]
    private void ShowNewer() => SelectAt(IndexOfSelected() - 1);

    [RelayCommand]
    private void ShowLatest() => SelectAt(0);

    /// <summary>How the enlarged photo is turned and flipped; raised as changed when that changes.</summary>
    public PhotoOrientation ViewerOrientation => SelectedPhoto?.Orientation ?? default;

    /// <summary>Turns the enlarged photo a quarter turn clockwise.</summary>
    [RelayCommand(CanExecute = nameof(CanRotateViewer))]
    private void RotateViewer() => Orient(orientation => orientation.RotatedClockwise());

    /// <summary>Mirrors the enlarged photo, as it is shown, left to right.</summary>
    [RelayCommand(CanExecute = nameof(CanRotateViewer))]
    private void FlipViewerHorizontally() => Orient(orientation => orientation.FlippedHorizontally());

    /// <summary>Mirrors the enlarged photo, as it is shown, top to bottom.</summary>
    [RelayCommand(CanExecute = nameof(CanRotateViewer))]
    private void FlipViewerVertically() => Orient(orientation => orientation.FlippedVertically());

    private void Orient(Func<PhotoOrientation, PhotoOrientation> change)
    {
        if (SelectedPhoto is { } photo)
        {
            photo.Orientation = change(photo.Orientation);
            OnPropertyChanged(nameof(ViewerOrientation));
        }
    }

    private bool CanRotateViewer() => SelectedPhoto is not null;

    private bool CanShowOlder() => SelectedPhoto is not null && IndexOfSelected() < _all.Count - 1;

    private bool CanShowNewer() => SelectedPhoto is not null && IndexOfSelected() > 0;

    private int IndexOfSelected() => SelectedPhoto is null ? -1 : _all.IndexOf(SelectedPhoto);

    private void SelectAt(int index)
    {
        if (index >= 0 && index < _all.Count)
        {
            Select(_all[index], bringDayIntoView: true);
        }
    }

    /// <summary>Selecting a thumbnail opens it in the viewer; selecting the open photo again closes the viewer.</summary>
    private void OnThumbnailClicked(PhotoViewModel photo) =>
        Select(ReferenceEquals(photo, SelectedPhoto) ? null : photo, bringDayIntoView: false);

    private void Select(PhotoViewModel? photo, bool bringDayIntoView)
    {
        if (ReferenceEquals(photo, SelectedPhoto))
        {
            return;
        }

        SelectedPhoto?.IsSelected = false;
        SelectedPhoto = photo;

        if (photo is not null)
        {
            photo.IsSelected = true;
            if (bringDayIntoView)
            {
                SelectedDay = FindDay(photo.Info.TakenAt);
            }
        }
    }

    partial void OnSelectedDayChanged(DayGroupViewModel? oldValue, DayGroupViewModel? newValue)
    {
        if (newValue is not null)
        {
            newValue.IsSelected = true;
        }

        // Thumbnails are only kept for the day on screen.
        if (oldValue is not null)
        {
            oldValue.IsSelected = false;
            foreach (var photo in oldValue.Photos)
            {
                photo.ReleaseThumbnail();
            }
        }
    }

    partial void OnSelectedPhotoChanged(PhotoViewModel? value)
    {
        if (value is null)
        {
            IsViewerSettingsOpen = false;
        }
    }

    partial void OnViewerHeightMetersChanged(double value)
    {
        _settings.ViewerHeightMeters = value;
        ScheduleSave();
    }

    partial void OnViewerDimEverythingChanged(bool value)
    {
        _settings.ViewerDimEverything = value;
        ScheduleSave();
    }

    partial void OnGalleryGlassBrightnessChanged(double value)
    {
        _settings.GalleryGlassBrightness = value;
        ScheduleSave();
    }

    partial void OnWristAngleDegreesChanged(double value)
    {
        _settings.WristAngleDegrees = value;
        ScheduleSave();
    }

    partial void OnWristToleranceDegreesChanged(double value)
    {
        _settings.WristToleranceDegrees = value;
        ScheduleSave();
    }

    partial void OnWristBrightnessChanged(double value)
    {
        _settings.WristBrightness = value;
        ScheduleSave();
    }

    partial void OnWristOffsetXChanged(double value)
    {
        _settings.WristOffsetX = value;
        ScheduleSave();
    }

    partial void OnWristOffsetYChanged(double value)
    {
        _settings.WristOffsetY = value;
        ScheduleSave();
    }

    partial void OnWristOffsetZChanged(double value)
    {
        _settings.WristOffsetZ = value;
        ScheduleSave();
    }

    partial void OnViewerSizeMetersChanged(double value)
    {
        _settings.ViewerSizeMeters = value;
        ScheduleSave();
    }

    partial void OnViewerFrameMetersChanged(double value)
    {
        _settings.ViewerFrameMeters = value;
        ScheduleSave();
    }

    partial void OnViewerFrameDarknessChanged(double value)
    {
        _settings.ViewerFrameDarkness = value;
        ScheduleSave();
    }

    partial void OnGalleryHeightMetersChanged(double value)
    {
        _settings.GalleryHeightMeters = value;
        ScheduleSave();
    }

    partial void OnViewerDistanceMetersChanged(double value)
    {
        _settings.ViewerDistanceMeters = value;
        ScheduleSave();
    }

    partial void OnAutoOpenNewPhotosChanged(bool value)
    {
        _settings.AutoOpenNewPhotos = value;
        ScheduleSave();
    }

    private void ScheduleSave()
    {
        // The constructor assigns the properties before the timer exists.
        if (_saveTimer is null)
        {
            return;
        }

        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveSettings()
    {
        try
        {
            _store.Save(_settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Settings are a convenience; the app keeps working without them.
            Log.Error("Could not save the settings", ex);
        }
    }

    private async Task ReloadAsync()
    {
        var version = ++_scanVersion;
        var folder = PhotoFolder;
        var excluded = _settings.ExcludedFolders.ToArray();
        var previousPath = SelectedPhoto?.Info.Path;
        var previousDay = SelectedDay?.Date;

        _watcher?.Dispose();
        _watcher = null;
        LibraryMessage = "Loading photos…";

        List<PhotoInfo> photos;
        List<string> folderNames = [];
        var scanTime = System.Diagnostics.Stopwatch.StartNew();
        Log.Info($"Reading the photo folder {Log.Path(folder)}");
        try
        {
            photos = await Task.Run(() => PhotoScanner.Scan(folder, excluded));
            folderNames = await Task.Run(() => PhotoScanner.ListFolderNames(folder));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Could not read the photo folder {Log.Path(folder)}", ex);
            photos = [];
        }

        Log.Info(
            $"Photo folder {Log.Path(folder)}: {photos.Count} photos, {photos.Count(p => p.CloudOnly)} of them online only, "
            + $"read in {scanTime.ElapsedMilliseconds} ms, skipping {string.Join(", ", excluded.Select(Log.Name))}");

        if (version != _scanVersion || _disposed)
        {
            return;
        }

        ShowFolderOptions(folderNames);
        Select(null, bringDayIntoView: false);
        SelectedDay = null;
        Days.Clear();
        _all.Clear();
        _byPath.Clear();

        DayGroupViewModel? day = null;
        foreach (var info in photos)
        {
            var photo = new PhotoViewModel(info, OnThumbnailClicked);
            _all.Add(photo);
            _byPath[info.Path] = photo;

            if (day is null || day.Date != info.TakenAt.Date)
            {
                day = new DayGroupViewModel(info.TakenAt);
                Days.Add(day);
            }

            day.Photos.Add(photo);
        }

        if (!Directory.Exists(folder))
        {
            LibraryMessage = $"The folder \"{folder}\" does not exist.";
        }
        else
        {
            LibraryMessage = _all.Count == 0 ? "No photos yet. New photos appear here automatically." : null;
            StartWatching(folder, excluded);
        }

        // A rescan keeps the open photo and the day on screen.
        if (previousPath is not null && _byPath.TryGetValue(previousPath, out var previous))
        {
            Select(previous, bringDayIntoView: false);
        }

        SelectedDay = Days.FirstOrDefault(d => d.Date == previousDay) ?? Days.FirstOrDefault();
    }

    /// <summary>
    /// Lists the folders that exist, plus excluded names that do not (so they can still be switched back).
    /// The list is left alone when the names did not change: a rescan started by one of its own
    /// switches must not replace the switch under the pointer.
    /// </summary>
    private void ShowFolderOptions(IEnumerable<string> existing)
    {
        var names = existing
            .Concat(_settings.ExcludedFolders)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (names.SequenceEqual(Folders.Select(f => f.Name), StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        Folders.Clear();
        foreach (var name in names)
        {
            var shown = !_settings.ExcludedFolders.Contains(name, StringComparer.OrdinalIgnoreCase);
            Folders.Add(new FolderOptionViewModel(name, shown, OnFolderOptionsChanged));
        }
    }

    private void OnFolderOptionsChanged()
    {
        _settings.ExcludedFolders = [.. Folders.Where(f => !f.IsShown).Select(f => f.Name)];
        ScheduleSave();
        _ = ReloadAsync();
    }

    private void StartWatching(string folder, IReadOnlyCollection<string> excluded)
    {
        try
        {
            var watcher = new PhotoWatcher(folder, excluded);
            watcher.PhotoAdded += (_, info) => Dispatcher.UIThread.Post(() => OnPhotoAdded(watcher, info));
            watcher.PhotoRemoved += (_, path) => Dispatcher.UIThread.Post(() => OnPhotoRemoved(watcher, path));
            watcher.Start();
            _watcher = watcher;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            // Without a watcher the Rescan button still works.
            Log.Error($"Could not watch the photo folder {Log.Path(folder)}", ex);
        }
    }

    private void OnPhotoAdded(PhotoWatcher source, PhotoInfo info)
    {
        if (!ReferenceEquals(source, _watcher) || _byPath.ContainsKey(info.Path))
        {
            return;
        }

        Log.Info($"New photo {Log.Path(info.Path)}");
        var photo = new PhotoViewModel(info, OnThumbnailClicked);
        _byPath[info.Path] = photo;
        _all.Insert(InsertIndex(_all, info.TakenAt), photo);

        var day = FindDay(info.TakenAt);
        if (day is null)
        {
            day = new DayGroupViewModel(info.TakenAt);
            var dayIndex = 0;
            while (dayIndex < Days.Count && Days[dayIndex].Date > day.Date)
            {
                dayIndex++;
            }

            Days.Insert(dayIndex, day);
        }

        day.Photos.Insert(InsertIndex(day.Photos, info.TakenAt), photo);
        LibraryMessage = null;

        if (AutoOpenNewPhotos)
        {
            Select(photo, bringDayIntoView: true);
        }
        else
        {
            SelectedDay ??= day;
        }

        ShowOlderCommand.NotifyCanExecuteChanged();
        ShowNewerCommand.NotifyCanExecuteChanged();
    }

    private void OnPhotoRemoved(PhotoWatcher source, string path)
    {
        if (!ReferenceEquals(source, _watcher) || !_byPath.Remove(path, out var photo))
        {
            return;
        }

        if (ReferenceEquals(photo, SelectedPhoto))
        {
            Select(null, bringDayIntoView: false);
        }

        _all.Remove(photo);

        var day = FindDay(photo.Info.TakenAt);
        if (day is not null)
        {
            day.Photos.Remove(photo);
            if (day.Photos.Count == 0)
            {
                if (ReferenceEquals(day, SelectedDay))
                {
                    SelectedDay = Days.FirstOrDefault(d => !ReferenceEquals(d, day));
                }

                Days.Remove(day);
            }
        }

        photo.ReleaseThumbnail();
        if (_all.Count == 0)
        {
            LibraryMessage = "No photos yet. New photos appear here automatically.";
        }

        ShowOlderCommand.NotifyCanExecuteChanged();
        ShowNewerCommand.NotifyCanExecuteChanged();
    }

    private DayGroupViewModel? FindDay(DateTime takenAt)
    {
        var date = takenAt.Date;
        foreach (var day in Days)
        {
            if (day.Date == date)
            {
                return day;
            }
        }

        return null;
    }

    /// <summary>Index that keeps a newest-first list sorted.</summary>
    private static int InsertIndex(IList<PhotoViewModel> list, DateTime takenAt)
    {
        var index = 0;
        while (index < list.Count && list[index].Info.TakenAt > takenAt)
        {
            index++;
        }

        return index;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _saveTimer.Stop();
        SaveSettings();
        _watcher?.Dispose();
    }
}
