namespace IntelliStorage.Core.Safety;

// A protected location, the reason shown to the user, and whether its caches are exempt.
public sealed record ProtectedRoot(string Root, string Reason, bool CacheExempt = false);

// Locations the app never deletes from, whatever the rules or the network say.
public sealed class ProtectedPaths
{
    // Path segments that mark cache or temp data.
    public static readonly IReadOnlyList<string> DefaultCacheSegments = new[]
    {
        "Temp", "tmp", "Cache", "cache2", "INetCache", "CrashDumps", "GPUCache", "Code Cache", "ShaderCache",
    };

    private readonly List<ProtectedRoot> _roots;
    private readonly string? _systemDriveRoot;
    private readonly IProgramDirectoryProbe? _programDirectories;
    private readonly HashSet<string> _cacheSegments;

    // Creates the protected set from roots, the system drive and an optional probe.
    public ProtectedPaths(
        IEnumerable<ProtectedRoot> roots,
        string? systemDriveRoot = null,
        IProgramDirectoryProbe? programDirectories = null,
        IEnumerable<string>? cacheSegments = null)
    {
        _roots = roots
            .Where(r => !string.IsNullOrWhiteSpace(r.Root))
            .Select(r => r with { Root = Normalize(r.Root) })
            .ToList();

        _systemDriveRoot = string.IsNullOrWhiteSpace(systemDriveRoot) ? null : Normalize(systemDriveRoot);
        _programDirectories = programDirectories;
        _cacheSegments = new HashSet<string>(cacheSegments ?? DefaultCacheSegments, StringComparer.OrdinalIgnoreCase);
    }

    // The protected set for this machine, including the app's own directories.
    public static ProtectedPaths ForThisMachine(params string[] appOwnDirectories) =>
        ForThisMachine(new ProgramDirectoryProbe(), appOwnDirectories);

    // Same, with a custom installation-directory probe or none.
    public static ProtectedPaths ForThisMachine(
        IProgramDirectoryProbe? programDirectories,
        params string[] appOwnDirectories)
    {
        var roots = new List<ProtectedRoot>();

        // The app's own directories come first, so their reason is the one reported.
        foreach (var directory in appOwnDirectories)
            roots.Add(new ProtectedRoot(directory, "IntelliStorage's own data"));

        roots.AddRange(new[]
        {
            new ProtectedRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "the Windows system folder"),
            new ProtectedRoot(Environment.GetFolderPath(Environment.SpecialFolder.System), "the Windows system folder"),
            new ProtectedRoot(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "an installed program's folder"),
            new ProtectedRoot(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "an installed program's folder"),
            new ProtectedRoot(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "shared program data"),

            // Program settings live here; only their cache folders may be deleted.
            new ProtectedRoot(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "a program's own settings", CacheExempt: true),
            new ProtectedRoot(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "a program's own data", CacheExempt: true),
        });

        var systemDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var systemDriveRoot = string.IsNullOrWhiteSpace(systemDirectory) ? null : Path.GetPathRoot(systemDirectory);

        return new ProtectedPaths(roots, systemDriveRoot, programDirectories);
    }

    // Why path may not be deleted, or null when it may.
    public string? ReasonFor(string path) => ReasonFor(path, isDirectory: false);

    // Whether a directory may be walked into; unlike Allows, the drive root's folders are fine.
    public bool AllowsDirectoryContents(string path) => ReasonFor(path, isDirectory: true) is null;

    private string? ReasonFor(string path, bool isDirectory)
    {
        if (string.IsNullOrWhiteSpace(path))
            return "the path is empty";

        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return "the path cannot be interpreted"; // unreadable beats guessed-at
        }

        var segments = full.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        // Never touch the Recycle Bin or System Volume Information.
        if (HasSegment(segments, "$Recycle.Bin") || HasSegment(segments, "System Volume Information"))
            return "a folder Windows manages itself";

        var isCache = segments.Any(_cacheSegments.Contains);

        foreach (var root in _roots)
        {
            if (!IsAtOrUnder(full, root.Root))
                continue;

            // Caches under program data folders are deletable.
            if (root.CacheExempt && isCache)
                continue;

            return root.Reason;
        }

        if (!isDirectory &&
            _systemDriveRoot is not null &&
            string.Equals(Normalize(Path.GetDirectoryName(full) ?? string.Empty), _systemDriveRoot, StringComparison.OrdinalIgnoreCase))
        {
            return "the root of the system drive";
        }

        // Last, because it is the only check that touches the disk.
        if (!isCache && _programDirectories?.IsInsideProgramDirectory(full) == true)
            return "an installed program's folder";

        return null;
    }

    public bool Allows(string path) => ReasonFor(path) is null;

    private static string Normalize(string path)
    {
        var full = path;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            // Keep the raw text: a root we cannot parse should still match itself literally.
        }

        return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    // Require a separator after the prefix, so C:\Windows does not match C:\Windows.old.
    private static bool IsAtOrUnder(string path, string root)
    {
        if (root.Length == 0 || !path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            return false;

        if (path.Length == root.Length)
            return true;

        var next = path[root.Length];
        return next == Path.DirectorySeparatorChar || next == Path.AltDirectorySeparatorChar;
    }

    private static bool HasSegment(IEnumerable<string> segments, string segment) =>
        segments.Any(part => string.Equals(part, segment, StringComparison.OrdinalIgnoreCase));
}
