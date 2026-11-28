namespace IntelliStorage.Core.Safety;

/// <param name="Root">The protected location itself.</param>
/// <param name="Reason">Shown to the user, so it has to say why in plain words.</param>
/// <param name="CacheExempt">
/// Whether a cache or temp folder inside this root is deletable after all. True for the roots that hold a
/// program's settings <em>and</em> its throwaway cache; false for the system folders, where the coarse rule
/// is the point.
/// </param>
public sealed record ProtectedRoot(string Root, string Reason, bool CacheExempt = false);

/// <summary>
/// The locations the app refuses to delete from, however the rules or the network judged the files in them.
///
/// Analysis still reports on these files: a 4 GB installer under Program Files is worth knowing about. What
/// this blocks is only the destructive step, because a cleanup tool that empties a system folder is worse
/// than one that misses a few gigabytes. The checked-in list is deliberately coarse for the same reason.
///
/// Three kinds of location are covered. The system folders, which are a fixed list. The folders where
/// programs keep their own settings, saves and licences — protected with an exemption, because the same
/// tree also holds the browser caches that are the most worthwhile thing on the disk to delete. And
/// installation directories anywhere on the machine, recognised by <see cref="IProgramDirectoryProbe"/>
/// from what is in them rather than from a fixed path, so that a program installed outside Program Files
/// is covered too.
/// </summary>
public sealed class ProtectedPaths
{
    /// <summary>
    /// Path segments that mark throwaway data. Inside a <see cref="ProtectedRoot.CacheExempt"/> root, or an
    /// installation directory, these step aside: a program's cache is rebuilt the next time it runs.
    /// </summary>
    public static readonly IReadOnlyList<string> DefaultCacheSegments = new[]
    {
        "Temp", "tmp", "Cache", "cache2", "INetCache", "CrashDumps", "GPUCache", "Code Cache", "ShaderCache",
    };

    private readonly List<ProtectedRoot> _roots;
    private readonly string? _systemDriveRoot;
    private readonly IProgramDirectoryProbe? _programDirectories;
    private readonly HashSet<string> _cacheSegments;

    /// <param name="roots">Directories whose contents may not be deleted, at any depth.</param>
    /// <param name="systemDriveRoot">
    /// If given, files sitting directly in it are protected too — that is where pagefile.sys and the boot
    /// files live. Deeper paths on the same drive are unaffected.
    /// </param>
    /// <param name="programDirectories">
    /// If given, installation directories found anywhere on the machine are protected as well.
    /// </param>
    /// <param name="cacheSegments">Overrides <see cref="DefaultCacheSegments"/>.</param>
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

    /// <summary>
    /// The machine's own system locations, the folders programs keep their data in, every installation
    /// directory the probe recognises, plus any directory the app keeps its own data in.
    /// </summary>
    /// <param name="appOwnDirectories">
    /// The app's install and data directories. These hold the model, the training answers and the scan
    /// snapshots; deleting them would destroy everything the network has learned, and they are usually
    /// stale and never read by anything else, which is exactly what the rules recommend deleting.
    /// </param>
    public static ProtectedPaths ForThisMachine(params string[] appOwnDirectories) =>
        ForThisMachine(new ProgramDirectoryProbe(), appOwnDirectories);

    /// <param name="programDirectories">
    /// The probe that recognises installation directories, or null to rely on the fixed list alone.
    /// </param>
    /// <param name="appOwnDirectories">The app's own install and data directories.</param>
    public static ProtectedPaths ForThisMachine(
        IProgramDirectoryProbe? programDirectories,
        params string[] appOwnDirectories)
    {
        var roots = new List<ProtectedRoot>();

        // First, so that the app's own data directory — which normally sits under AppData — is reported as
        // such rather than as some program's data folder.
        foreach (var directory in appOwnDirectories)
            roots.Add(new ProtectedRoot(directory, "IntelliStorage's own data"));

        roots.AddRange(new[]
        {
            new ProtectedRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "the Windows system folder"),
            new ProtectedRoot(Environment.GetFolderPath(Environment.SpecialFolder.System), "the Windows system folder"),
            new ProtectedRoot(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "an installed program's folder"),
            new ProtectedRoot(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "an installed program's folder"),
            new ProtectedRoot(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "shared program data"),

            // Where programs keep their settings, saves and licence files. A file here can be years old and
            // still be the only thing standing between the user and a lost game save, so the stale-file
            // rule must not reach it — except in the cache folders, which is where the real waste is.
            new ProtectedRoot(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "a program's own settings", CacheExempt: true),
            new ProtectedRoot(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "a program's own data", CacheExempt: true),
        });

        var systemDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var systemDriveRoot = string.IsNullOrWhiteSpace(systemDirectory) ? null : Path.GetPathRoot(systemDirectory);

        return new ProtectedPaths(roots, systemDriveRoot, programDirectories);
    }

    /// <summary>Why <paramref name="path"/> may not be deleted, or null when it may.</summary>
    public string? ReasonFor(string path) => ReasonFor(path, isDirectory: false);

    /// <summary>
    /// Whether a directory is worth walking into at all.
    ///
    /// Not the same question as <see cref="Allows"/>, and the difference matters: the system drive's root
    /// protects the <em>files</em> sitting in it, which is where pagefile.sys and the boot files live — but
    /// asking <see cref="ReasonFor"/> about <c>C:\Users</c> says "the root of the system drive" too,
    /// because from a path alone a folder in the root looks exactly like a file in it. Using that to prune
    /// a walk would throw away every top-level folder of the system drive, which is most of the disk.
    /// </summary>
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

        // The bin is where the deletions the model is measured against live. Reaching into it would both
        // destroy that record and, since a recycled file is already deleted, achieve nothing.
        if (HasSegment(segments, "$Recycle.Bin") || HasSegment(segments, "System Volume Information"))
            return "a folder Windows manages itself";

        var isCache = segments.Any(_cacheSegments.Contains);

        foreach (var root in _roots)
        {
            if (!IsAtOrUnder(full, root.Root))
                continue;

            // A cache folder under a program's data directory is throwaway by definition, and sparing it
            // would cost the tool the single biggest win on a typical disk.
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

    // Prefix matching alone would make C:\Windows protect C:\Windows.old, so the next character has to be
    // a separator — or nothing at all, for the directory itself.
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
