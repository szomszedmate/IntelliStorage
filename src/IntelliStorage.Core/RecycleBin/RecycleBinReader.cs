namespace IntelliStorage.Core.RecycleBin;

/// <summary>
/// Lists what is in the Recycle Bin right now.
///
/// The bin is only a source of events, never the record: emptying it would erase the history, so observed
/// deletions are written to a log of their own (see <c>DeletionOutcomeStore</c>). Reading is best-effort
/// throughout — a drive can disappear, a folder can belong to another user, a <c>$I</c> file can be half
/// written at the moment it is read — and none of that is worth an exception.
/// </summary>
public sealed class RecycleBinReader
{
    private readonly IReadOnlyList<string> _directories;

    /// <param name="directories">Folders holding <c>$I…</c> files. Defaults to this user's bin on every fixed drive.</param>
    public RecycleBinReader(IReadOnlyList<string>? directories = null)
    {
        _directories = directories ?? DefaultDirectories();
    }

    public IReadOnlyList<string> Directories => _directories;

    public IReadOnlyList<RecycleBinEntry> ReadAll() =>
        ReadItems().Select(item => item.Entry).ToList();

    /// <summary>
    /// The same contents, but with the two file paths behind each entry kept. Restoring needs them: the
    /// <c>$R</c> half has to be moved back and the <c>$I</c> half deleted.
    /// </summary>
    public IReadOnlyList<RecycleBinItem> ReadItems()
    {
        var items = new List<RecycleBinItem>();

        foreach (var directory in _directories)
        foreach (var infoFile in InfoFilesIn(directory))
        {
            if (RecycleBinInfoFile.TryRead(infoFile) is not { } entry)
                continue;

            var dataFile = Path.Combine(
                directory,
                RecycleBinInfoFile.DataFileNameFor(Path.GetFileName(infoFile)));

            items.Add(new RecycleBinItem(infoFile, dataFile, entry));
        }

        return items;
    }

    private static IEnumerable<string> InfoFilesIn(string directory)
    {
        try
        {
            if (!Directory.Exists(directory))
                return Array.Empty<string>();

            return Directory.EnumerateFiles(directory)
                .Where(path => RecycleBinInfoFile.IsInfoFileName(Path.GetFileName(path)))
                .ToList(); // materialised inside the try, so a mid-enumeration failure is caught here
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>
    /// This user's own bin folder on each fixed drive: <c>&lt;drive&gt;\$Recycle.Bin\&lt;SID&gt;</c>.
    /// Other users' folders are deliberately left out — they are not readable, and not ours to look at.
    /// </summary>
    public static IReadOnlyList<string> DefaultDirectories(string? userSid = null)
    {
        userSid ??= CurrentUserSid();
        if (userSid is null)
            return Array.Empty<string>();

        var directories = new List<string>();

        foreach (var drive in ReadyFixedDrives())
            directories.Add(Path.Combine(drive, "$Recycle.Bin", userSid));

        return directories;
    }

    private static IEnumerable<string> ReadyFixedDrives()
    {
        DriveInfo[] drives;
        try
        {
            drives = DriveInfo.GetDrives();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }

        return drives
            .Where(drive => drive.DriveType == DriveType.Fixed && drive.IsReady)
            .Select(drive => drive.RootDirectory.FullName)
            .ToList();
    }

    private static string? CurrentUserSid()
    {
        if (!OperatingSystem.IsWindows())
            return null;

        try
        {
            return System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }
}
