using CommunityToolkit.Mvvm.ComponentModel;

namespace TrueFrame.App.ViewModels;

/// <summary>A folder name below the photo folder that can be shown in the gallery or left out.</summary>
public partial class FolderOptionViewModel(string name, bool isShown, Action changed) : ObservableObject
{
    public string Name { get; } = name;

    /// <summary>Whether photos in folders of this name are listed.</summary>
    [ObservableProperty]
    public partial bool IsShown { get; set; } = isShown;

    partial void OnIsShownChanged(bool value) => changed();
}
