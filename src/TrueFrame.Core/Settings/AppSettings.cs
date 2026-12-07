namespace TrueFrame.Core.Settings;

public sealed class AppSettings
{
    /// <summary>Photo folder. Null means "detect the VRChat folder automatically".</summary>
    public string? PhotoFolder { get; set; }

    public List<string> ExcludedFolders { get; set; } = ["Emoji", "Stickers", "Prints"];

    /// <summary>Open a freshly taken photo in the enlarged viewer without having to select it.</summary>
    public bool AutoOpenNewPhotos { get; set; } = true;

    /// <summary>Longest edge of the enlarged viewer in meters.</summary>
    public double ViewerSizeMeters { get; set; } = 2.0;

    /// <summary>How far in front of the gallery (toward the user) the enlarged viewer floats, in meters.</summary>
    public double ViewerDistanceMeters { get; set; } = 0.35; // At least 0.15: the gallery's own panels float up to 0.07 in front of it.

    /// <summary>
    /// How far a soft, dark frame reaches out around the enlarged photo, in meters. It calms the
    /// surroundings of the photo; 0 turns it off.
    /// </summary>
    public double ViewerFrameMeters { get; set; } = 0.25;

    /// <summary>How dark the frame around the enlarged photo is where it is densest, from 0 to 1.</summary>
    public double ViewerFrameDarkness { get; set; } = 0.7;

    /// <summary>Height of the middle of the gallery relative to the eyes, in meters. Negative is below.</summary>
    public double GalleryHeightMeters { get; set; } = -0.15;

    /// <summary>Height of the middle of the enlarged photo relative to the eyes, in meters. Kept apart from the gallery's.</summary>
    public double ViewerHeightMeters { get; set; } = -0.15;

    /// <summary>Darken the whole view around the enlarged photo instead of only a frame around it.</summary>
    public bool ViewerDimEverything { get; set; }

    /// <summary>
    /// Brightness of the glass of the gallery panels, from 0 (black) to 1 (white). In very bright
    /// worlds white glass washes out and the text on it is lost; darker glass keeps it readable.
    /// </summary>
    public double GalleryGlassBrightness { get; set; } = 1.0;

    /// <summary>How far the left wrist is turned over when its light shows, in degrees: 0 with the top of the controller towards the eyes, 90 edge-on, 180 with its underside towards them.</summary>
    public double WristAngleDegrees { get; set; } = 85;

    /// <summary>How far from <see cref="WristAngleDegrees"/> the wrist may be turned, either way, for the light to show.</summary>
    public double WristToleranceDegrees { get; set; } = 30;

    /// <summary>Opacity of the wrist light, 0.1 to 1.</summary>
    public double WristBrightness { get; set; } = 1;

    /// <summary>Where the wrist light sits, in meters along the controller's own axes: to its right.</summary>
    public double WristOffsetX { get; set; }

    /// <summary>Where the wrist light sits: above the controller.</summary>
    public double WristOffsetY { get; set; }

    /// <summary>Where the wrist light sits: further back along the forearm.</summary>
    public double WristOffsetZ { get; set; }

    /// <summary>
    /// The way the SteamVR laser leaves the left and the right controller, in the controller's own axes
    /// (x, y, z each). Learned from where the laser lands; null until then.
    /// </summary>
    public double[]? LaserDirections { get; set; }

    /// <summary>
    /// The port on this computer where other programs, such as a launcher, show and hide the gallery
    /// over HTTP. 0 turns this off.
    /// </summary>
    public int ControlPort { get; set; } = DefaultControlPort;

    public const int DefaultControlPort = 47110;

    /// <summary>
    /// Whether the light on the left wrist is there to show and hide the gallery. Turned off for a
    /// launcher that does it through <see cref="ControlPort"/> instead. The light stays whenever
    /// that port is not listening, since nothing else could bring the gallery up then.
    /// </summary>
    public bool WristLight { get; set; } = true;

    public void Normalize()
    {
        if (LaserDirections is { Length: not 6 } || LaserDirections?.Any(v => !double.IsFinite(v)) == true)
        {
            LaserDirections = null;
        }

        if (ControlPort is < 0 or > 65535)
        {
            ControlPort = DefaultControlPort;
        }

        ExcludedFolders ??= [];
        ViewerSizeMeters = Math.Clamp(ViewerSizeMeters, 0.5, 4.0);
        ViewerDistanceMeters = Math.Clamp(ViewerDistanceMeters, 0.15, 1.5);
        ViewerFrameMeters = Math.Clamp(ViewerFrameMeters, 0, 2.0);
        ViewerFrameDarkness = Math.Clamp(ViewerFrameDarkness, 0.1, 1.0);
        GalleryHeightMeters = Math.Clamp(GalleryHeightMeters, -1.0, 1.0);
        ViewerHeightMeters = Math.Clamp(ViewerHeightMeters, -1.0, 1.0);
        GalleryGlassBrightness = Math.Clamp(GalleryGlassBrightness, 0, 1);
        WristAngleDegrees = Math.Clamp(WristAngleDegrees, 0, 180);
        WristToleranceDegrees = Math.Clamp(WristToleranceDegrees, 5, 90);
        WristBrightness = Math.Clamp(WristBrightness, 0.1, 1);
        WristOffsetX = Math.Clamp(WristOffsetX, -0.15, 0.15);
        WristOffsetY = Math.Clamp(WristOffsetY, -0.15, 0.15);
        WristOffsetZ = Math.Clamp(WristOffsetZ, -0.15, 0.15);
    }
}
