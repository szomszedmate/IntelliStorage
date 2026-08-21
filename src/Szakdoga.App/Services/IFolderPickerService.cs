namespace Szakdoga.App.Services;

public interface IFolderPickerService
{
    Task<string?> PickFolderAsync();
}
