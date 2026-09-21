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

        try
        {
            return folders.Count > 0 ? folders[0].Path.LocalPath : null;
        } catch (System.InvalidOperationException)
        {
            _notificationManager.Show(new Notification("Error", "Cannot select a whole ass disk", NotificationType.Error, TimeSpan.FromSeconds(30)));
            return null;
        }
    }
}
