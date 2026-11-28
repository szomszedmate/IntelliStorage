using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using Avalonia.Platform.Storage;

namespace IntelliStorage.App.Services;

public sealed class StorageProviderFolderPickerService(Window owner) : IFolderPickerService
{
    private readonly WindowNotificationManager _notificationManager =
        new(owner) { Position = NotificationPosition.BottomRight };

    public async Task<string?> PickFolderAsync()
    {
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Select a folder to analyze",
            AllowMultiple = false,
        });

        if (folders.Count == 0)
            return null;

        var path = LocalPathOf(folders[0]);

        if (path is null)
        {
            _notificationManager.Show(new Notification(
                "Could not use that location",
                "Only folders on this computer can be analyzed. A path can also be typed into the box directly.",
                NotificationType.Error,
                TimeSpan.FromSeconds(10)));
        }

        return path;
    }

    /// <summary>
    /// The folder's path on this machine, or null if it has none.
    /// </summary>
    /// <remarks>
    /// Picking a whole drive used to fail here. <see cref="Uri.LocalPath"/> throws for a relative URI, and
    /// that is what the Windows dialog hands back for a drive root — so selecting <c>D:\</c>, the most
    /// obvious thing to do with a disk cleanup tool, reported "cannot select a whole disk".
    ///
    /// <c>TryGetLocalPath</c> is the asking-politely version and handles the drive root. The fallbacks
    /// below cover the rest: a path that only arrives as a URI, and the drive root's own quirk of naming
    /// itself with the volume label rather than the letter.
    /// </remarks>
    private static string? LocalPathOf(IStorageFolder folder)
    {
        var path = folder.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
            return path;

        try
        {
            if (folder.Path.IsAbsoluteUri && folder.Path.IsFile)
            {
                var fromUri = folder.Path.LocalPath;
                if (!string.IsNullOrWhiteSpace(fromUri) && Directory.Exists(fromUri))
                    return fromUri;
            }
        }
        catch (InvalidOperationException)
        {
            // A relative URI; the name is all there is to go on.
        }

        // "D:\" arrives as a name like "Data (D:)" on Windows, so pull the letter back out of it.
        return DriveRootFromName(folder.Name);
    }

    private static string? DriveRootFromName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;

        foreach (var drive in DriveInfo.GetDrives())
        {
            var letter = drive.Name.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            // Matches both a bare "D:" and the dialog's "Label (D:)".
            if (name.Contains(letter, StringComparison.OrdinalIgnoreCase) && Directory.Exists(drive.Name))
                return drive.Name;
        }

        return null;
    }
}
