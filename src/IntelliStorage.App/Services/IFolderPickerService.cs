namespace IntelliStorage.App.Services;

public interface IFolderPickerService
{
    Task<string?> PickFolderAsync();
}
