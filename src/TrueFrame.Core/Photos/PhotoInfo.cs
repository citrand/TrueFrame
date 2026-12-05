namespace TrueFrame.Core.Photos;

/// <summary>A single photo on disk.</summary>
/// <param name="Path">Absolute path of the image file.</param>
/// <param name="TakenAt">Local time the photo was taken.</param>
/// <param name="Width">Pixel width, if it is known.</param>
/// <param name="Height">Pixel height, if it is known.</param>
/// <param name="World">Name of the VRChat world the photo was taken in, if the file records it.</param>
/// <param name="CloudOnly">The file was online only when it was found, so nothing was read from it.</param>
public sealed record PhotoInfo(
    string Path, DateTime TakenAt, int? Width = null, int? Height = null, string? World = null, bool CloudOnly = false);
