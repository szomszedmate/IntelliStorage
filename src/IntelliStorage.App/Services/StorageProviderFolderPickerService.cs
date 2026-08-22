using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace IntelliStorage.App.Services;

public sealed class StorageProviderFolderPickerService(Window owner) : IFolderPickerService
{
    public async Task<string?> PickFolderAsync()
    {
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Select a folder to analyze",
            AllowMultiple = false,
        });

        return folders.Count > 0 ? folders[0].Path.LocalPath : null;
    }
}
