namespace IntelliStorage.Core.RecycleBin;

// Lists the current user's Recycle Bin entries; reading is best-effort.
public sealed class RecycleBinReader
{
    private readonly IReadOnlyList<string> _directories;

    // directories: Folders holding $I… files. Defaults to this user's bin on every fixed drive.
    public RecycleBinReader(IReadOnlyList<string>? directories = null)
    {
        _directories = directories ?? DefaultDirectories();
    }

    public IReadOnlyList<string> Directories => _directories;

    public IReadOnlyList<RecycleBinEntry> ReadAll() =>
        ReadItems().Select(item => item.Entry).ToList();

    // The bin entries together with their $I and $R file paths.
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

    // This user's bin folder on each fixed drive.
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
