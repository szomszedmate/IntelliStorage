using System.ComponentModel;
using System.Diagnostics;
using IntelliStorage.Core.IO;

namespace IntelliStorage.App.Services;

// Opens a temporary copy of a file, so the original's access time stays unchanged.
public static class SafeFileOpener
{
    // Returns an error/refusal message, or null when the copy was opened.
    public static async Task<string?> OpenCopyAsync(string path, PreviewCopier copier)
    {
        var decision = PreviewPolicy.Evaluate(path);
        if (!decision.IsAllowed)
            return decision.Reason;

        try
        {
            copier.CleanUp(); // drop earlier previews; ones still open in a viewer are skipped

            var copyPath = await Task.Run(() => copier.CreateCopy(path));

            Process.Start(new ProcessStartInfo { FileName = copyPath, UseShellExecute = true });
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
        {
            return $"Could not open a copy: {ex.Message}";
        }
    }
}
