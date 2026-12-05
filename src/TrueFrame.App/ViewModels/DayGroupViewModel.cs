using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace TrueFrame.App.ViewModels;

/// <summary>All photos taken on one calendar day, newest first.</summary>
public partial class DayGroupViewModel : ObservableObject
{
    public DayGroupViewModel(DateTime date)
    {
        Date = date.Date;
        Title = Date.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);
        Weekday = Date.ToString("ddd", CultureInfo.InvariantCulture);
        Photos.CollectionChanged += (_, _) => OnPropertyChanged(nameof(CountText));
    }

    /// <summary>Whether this is the day whose photos are listed.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public DateTime Date { get; }

    public string Title { get; }

    public string Weekday { get; }

    /// <summary>The line shown in the list of days, for example "2026/12/05 - Sat".</summary>
    public string ListTitle => $"{Title} - {Weekday}";

    public ObservableCollection<PhotoViewModel> Photos { get; } = [];

    public string CountText => Photos.Count == 1 ? "1 photo" : $"{Photos.Count} photos";
}
