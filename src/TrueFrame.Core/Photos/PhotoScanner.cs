using System.IO.Enumeration;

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
    public static PhotoInfo Describe(string path) => Describe(path, IsCloudOnly(path));

    private static PhotoInfo Describe(string path, bool cloudOnly)
    {
        // Reading a file that a cloud drive such as OneDrive keeps online only makes Windows download
        // it. A scan would fetch the whole library that way, one file after the other, so such a file
        // is described from its name and time alone.
        var metadata = cloudOnly ? PhotoMetadata.Empty : PhotoMetadata.Read(path);
        var name = Path.GetFileName(path);

        var takenAt = metadata.TakenAt
            ?? (VRChatFileName.TryParseTimestamp(name, out var fromName) ? fromName : File.GetLastWriteTime(path));

        int? width = metadata.Width, height = metadata.Height;
        if ((width is null || height is null) && VRChatFileName.TryParseResolution(name, out var w, out var h))
        {
            width = w;
            height = h;
        }

        return new PhotoInfo(path, takenAt, width, height, metadata.World, cloudOnly);
    }

    // FILE_ATTRIBUTE_OFFLINE, FILE_ATTRIBUTE_RECALL_ON_OPEN and FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS.
    private const FileAttributes CloudOnlyAttributes =
        FileAttributes.Offline | (FileAttributes)0x40000 | (FileAttributes)0x400000;

    private static bool IsCloudOnly(FileAttributes attributes) => (attributes & CloudOnlyAttributes) != 0;

    /// <summary>
    /// Whether the content of the file is not on this computer and would be downloaded when read.
    /// The attributes are taken from the listing of the folder, like the scan does: Windows reports
    /// some of them only there, not when a single file is asked about.
    /// </summary>
    public static bool IsCloudOnly(string path)
    {
        try
        {
            if (Path.GetDirectoryName(path) is not { Length: > 0 } folder)
            {
                return false;
            }

            foreach (var file in new DirectoryInfo(folder).EnumerateFiles(Path.GetFileName(path)))
            {
                return IsCloudOnly(file.Attributes);
            }

            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>
    /// Names of the folders below <paramref name="root"/>, at any depth, that photos can be filtered by.
    /// The folders VRChat sorts photos into by date are not listed: one per month (2026-12), or one
    /// per day (2026-12-06) as older versions made them. Their photos are always shown.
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
            if (!IsDateFolder(name))
            {
                names.Add(name);
            }
        }

        return [.. names];
    }

    /// <summary>Whether the name is a year and month (2026-12), or a year, month and day (2026-12-06).</summary>
    private static bool IsDateFolder(string name)
    {
        if (name.Length != 7 && name.Length != 10)
        {
            return false;
        }

        for (var i = 0; i < name.Length; i++)
        {
            var dash = i is 4 or 7;
            if (dash ? name[i] != '-' : !char.IsAsciiDigit(name[i]))
            {
                return false;
            }
        }

        return true;
    }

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

        // The listing itself says which files are online only, without asking about each file again.
        var files = new FileSystemEnumerable<(string Path, FileAttributes Attributes)>(
            root,
            static (ref FileSystemEntry entry) => (entry.ToFullPath(), entry.Attributes),
            options)
        {
            ShouldIncludePredicate = static (ref FileSystemEntry entry) => !entry.IsDirectory,
        };

        foreach (var (file, attributes) in files)
        {
            if (IsPhotoFile(file) && !IsExcluded(root, file, excludedFolderNames))
            {
                result.Add(Describe(file, IsCloudOnly(attributes)));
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
