namespace TrueFrame.Core.Photos;

/// <summary>Finds photos below a root folder.</summary>
public static class PhotoScanner
{
    private static readonly HashSet<string> Extensions =
        new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg" };

    public static bool IsPhotoFile(string path) => Extensions.Contains(Path.GetExtension(path));

    /// <summary>
    /// Returns true when <paramref name="path"/> lies inside one of the excluded
    /// folder names (matched against every directory segment below <paramref name="root"/>).
    /// </summary>
    public static bool IsExcluded(string root, string path, IReadOnlyCollection<string> excludedFolderNames)
    {
        if (excludedFolderNames.Count == 0)
        {
            return false;
        }

        var relative = Path.GetRelativePath(root, path);
        var segments = relative.Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);

        // The last segment is the file name itself.
        for (var i = 0; i < segments.Length - 1; i++)
        {
            if (excludedFolderNames.Contains(segments[i], StringComparer.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Describes a photo from the metadata inside the file. Edited copies can lack that metadata; for
    /// those the time and size VRChat puts into the file name are used, and failing that the file time.
    /// </summary>
    public static PhotoInfo Describe(string path)
    {
        var metadata = PhotoMetadata.Read(path);
        var name = Path.GetFileName(path);

        var takenAt = metadata.TakenAt
            ?? (VRChatFileName.TryParseTimestamp(name, out var fromName) ? fromName : File.GetLastWriteTime(path));

        int? width = metadata.Width, height = metadata.Height;
        if ((width is null || height is null) && VRChatFileName.TryParseResolution(name, out var w, out var h))
        {
            width = w;
            height = h;
        }

        return new PhotoInfo(path, takenAt, width, height, metadata.World);
    }

    /// <summary>
    /// Names of the folders below <paramref name="root"/>, at any depth, that photos can be filtered by.
    /// The year-month folders VRChat sorts photos into (2026-12) are not listed.
    /// </summary>
    public static List<string> ListFolderNames(string root)
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(root))
        {
            return [.. names];
        }

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        };
        foreach (var directory in Directory.EnumerateDirectories(root, "*", options))
        {
            var name = Path.GetFileName(directory);
            if (!IsMonthFolder(name))
            {
                names.Add(name);
            }
        }

        return [.. names];
    }

    private static bool IsMonthFolder(string name) =>
        name.Length == 7 && name[4] == '-'
        && name.AsSpan(0, 4).IndexOfAnyExceptInRange('0', '9') < 0
        && name.AsSpan(5).IndexOfAnyExceptInRange('0', '9') < 0;

    /// <summary>Scans <paramref name="root"/> recursively. The result is ordered newest first.</summary>
    public static List<PhotoInfo> Scan(string root, IReadOnlyCollection<string>? excludedFolderNames = null)
    {
        excludedFolderNames ??= [];
        var result = new List<PhotoInfo>();
        if (!Directory.Exists(root))
        {
            return result;
        }

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        };

        foreach (var file in Directory.EnumerateFiles(root, "*", options))
        {
            if (IsPhotoFile(file) && !IsExcluded(root, file, excludedFolderNames))
            {
                result.Add(Describe(file));
            }
        }

        result.Sort(static (a, b) =>
        {
            var byTime = b.TakenAt.CompareTo(a.TakenAt);
            return byTime != 0 ? byTime : string.CompareOrdinal(b.Path, a.Path);
        });
        return result;
    }
}
