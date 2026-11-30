namespace IntelliStorage.Core.Safety;

// Whether a file sits in a directory that belongs to an installed program.
public interface IProgramDirectoryProbe
{
    bool IsInsideProgramDirectory(string filePath);
}

// Recognises installation folders by the native libraries in them.
public sealed class ProgramDirectoryProbe : IProgramDirectoryProbe
{
    // How many levels above the file's folder are examined.
    public const int DefaultAncestorDepth = 3;

    private static readonly HashSet<string> LibraryExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".dll", ".sys", ".ocx", ".drv", ".winmd", ".pyd", ".node", ".so", ".dylib",
    };

    private readonly int _ancestorDepth;
    private readonly Func<string, IEnumerable<string>> _listFileNames;
    private readonly HashSet<string> _neverProgramDirectories;

    // One probe per directory, however many files of it are asked about.
    private readonly Dictionary<string, bool> _cache = new(StringComparer.OrdinalIgnoreCase);

    // Creates the probe; the directory listing and excluded folders are injectable for tests.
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

    // The folders a user keeps their own files in, which no amount of libraries makes an install.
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
            // An unreadable directory is not treated as an installation.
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
