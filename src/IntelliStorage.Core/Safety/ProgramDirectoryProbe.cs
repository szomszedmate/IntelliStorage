namespace IntelliStorage.Core.Safety;

/// <summary>Whether a file sits in a directory that belongs to an installed program.</summary>
public interface IProgramDirectoryProbe
{
    bool IsInsideProgramDirectory(string filePath);
}

/// <summary>
/// Recognises a program's own directory by what is in it rather than by where it is.
///
/// <see cref="ProtectedPaths"/>'s fixed list only covers the standard install locations, which leaves every
/// program installed somewhere else unguarded: a Steam library on a second drive, a portable tool in
/// <c>D:\Tools</c>, anything the user unpacked by hand. Those look exactly like a pile of big, rarely
/// touched files, which is what the rules recommend deleting.
///
/// The signal is a native library sitting next to the file. An install directory almost always has one; a
/// Downloads folder full of standalone installers almost never does. Taking a lone <c>.exe</c> as proof
/// would turn Downloads itself into a protected location, which would break the tool's main use, so an
/// <c>.exe</c> on its own deliberately does not count.
/// </summary>
public sealed class ProgramDirectoryProbe : IProgramDirectoryProbe
{
    /// <summary>How many levels above the file's own directory are examined.</summary>
    /// <remarks>
    /// A game's assets sit a few levels below the executable (<c>...\Game\data\textures\x.pak</c>), so the
    /// file's own directory is not enough. The walk stops before the drive root either way: one stray
    /// library in <c>D:\</c> must not protect the whole drive.
    /// </remarks>
    public const int DefaultAncestorDepth = 3;

    private static readonly HashSet<string> LibraryExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".dll", ".sys", ".ocx", ".drv", ".winmd", ".pyd", ".node", ".so", ".dylib",
    };

    private readonly int _ancestorDepth;
    private readonly Func<string, IEnumerable<string>> _listFileNames;
    private readonly HashSet<string> _neverProgramDirectories;

    /// <summary>One probe per directory, however many files of it are asked about.</summary>
    private readonly Dictionary<string, bool> _cache = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="ancestorDepth">Levels above the file's own directory to examine.</param>
    /// <param name="listFileNames">
    /// Lists a directory's file names. Injectable so the tests do not need a real install on disk; the
    /// default reads the file system and treats an unreadable directory as empty.
    /// </param>
    /// <param name="neverProgramDirectories">
    /// Directories that are never treated as an install location however many libraries they hold. The
    /// user's own content folders, by default: a DLL loose in Downloads is a download, not an installation.
    /// Only the directory itself is spared, not what is under it — an unpacked program in
    /// <c>Downloads\SomeApp</c> is still an unpacked program.
    /// </param>
    public ProgramDirectoryProbe(
        int ancestorDepth = DefaultAncestorDepth,
        Func<string, IEnumerable<string>>? listFileNames = null,
        IEnumerable<string>? neverProgramDirectories = null)
    {
        _ancestorDepth = Math.Max(0, ancestorDepth);
        _listFileNames = listFileNames ?? ListFileNamesOnDisk;
        _neverProgramDirectories = new HashSet<string>(
            (neverProgramDirectories ?? UserContentDirectories()).Select(TrimSeparators),
            StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The folders a user keeps their own files in, which no amount of libraries makes an install.</summary>
    public static IEnumerable<string> UserContentDirectories()
    {
        var folders = new[]
        {
            Environment.SpecialFolder.UserProfile,
            Environment.SpecialFolder.Desktop,
            Environment.SpecialFolder.MyDocuments,
            Environment.SpecialFolder.MyPictures,
            Environment.SpecialFolder.MyVideos,
            Environment.SpecialFolder.MyMusic,
        };

        foreach (var folder in folders)
        {
            var path = Environment.GetFolderPath(folder);
            if (!string.IsNullOrWhiteSpace(path))
                yield return path;
        }

        // Downloads has no SpecialFolder of its own, and it is the one folder this must never claim.
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(profile))
            yield return Path.Combine(profile, "Downloads");
    }

    public bool IsInsideProgramDirectory(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return false;

        string? directory;
        try
        {
            directory = Path.GetDirectoryName(Path.GetFullPath(filePath));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false; // ProtectedPaths refuses an unreadable path before it ever gets here
        }

        for (var level = 0; level <= _ancestorDepth && !string.IsNullOrEmpty(directory); level++)
        {
            var trimmed = TrimSeparators(directory);

            if (IsDriveRoot(directory))
                break;

            if (!_neverProgramDirectories.Contains(trimmed) && HoldsProgramLibraries(trimmed))
                return true;

            directory = Path.GetDirectoryName(directory);
        }

        return false;
    }

    private bool HoldsProgramLibraries(string directory)
    {
        if (_cache.TryGetValue(directory, out var cached))
            return cached;

        var result = false;
        try
        {
            foreach (var name in _listFileNames(directory))
            {
                if (LibraryExtensions.Contains(Path.GetExtension(name)))
                {
                    result = true;
                    break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // A directory we cannot read is not evidence of an installation either way — and it must not
            // bring down the scan it is part of.
            result = false;
        }

        _cache[directory] = result;
        return result;
    }

    private static IEnumerable<string> ListFileNamesOnDisk(string directory)
    {
        try
        {
            return Directory.EnumerateFiles(directory).Select(Path.GetFileName).OfType<string>().ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // A directory we cannot read is not evidence of an installation either way.
            return Array.Empty<string>();
        }
    }

    private static bool IsDriveRoot(string directory) =>
        string.Equals(
            TrimSeparators(directory),
            TrimSeparators(Path.GetPathRoot(directory) ?? string.Empty),
            StringComparison.OrdinalIgnoreCase);

    private static string TrimSeparators(string path) =>
        path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
}
