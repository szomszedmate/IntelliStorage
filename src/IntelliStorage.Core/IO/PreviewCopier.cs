namespace IntelliStorage.Core.IO;

/// <summary>
/// Makes throw-away copies of files so they can be opened in another program without that program
/// ever touching the original (opening a file changes its last-access time).
/// The original is read with <see cref="AccessTimeSafeReader"/>, so its dates stay as they were.
/// </summary>
public sealed class PreviewCopier(string previewDirectory)
{
    public string PreviewDirectory { get; } = previewDirectory;

    /// <summary>Copies the file and returns the path of the copy (same file name, in its own sub-folder).</summary>
    public string CreateCopy(string sourcePath)
    {
        var sourceInfo = new FileInfo(sourcePath);
        var writeTimeUtc = sourceInfo.LastWriteTimeUtc;

        var folder = Path.Combine(PreviewDirectory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var copyPath = Path.Combine(folder, Path.GetFileName(sourcePath));

        using (var source = AccessTimeSafeReader.Open(sourcePath))
        using (var target = new FileStream(copyPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            source.Stream.CopyTo(target);
        }

        // Keep the "downloaded from the internet" mark: without it, a downloaded Office document
        // would open in full edit mode instead of Protected View.
        CopyZoneIdentifier(sourcePath, copyPath);

        File.SetLastWriteTimeUtc(copyPath, writeTimeUtc);
        return copyPath;
    }

    /// <summary>Best-effort removal of all previews. Copies still open in a viewer are left for next time.</summary>
    public void CleanUp()
    {
        if (!Directory.Exists(PreviewDirectory))
            return;

        foreach (var folder in Directory.EnumerateDirectories(PreviewDirectory))
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static void CopyZoneIdentifier(string sourcePath, string copyPath)
    {
        try
        {
            using var source = AccessTimeSafeReader.Open(sourcePath, ":Zone.Identifier");
            using var target = new FileStream(copyPath + ":Zone.Identifier", FileMode.Create, FileAccess.Write);
            source.Stream.CopyTo(target);
        }
        catch (FileNotFoundException)
        {
            // Not a downloaded file: nothing to copy.
        }
        catch (IOException)
        {
            // E.g. a volume without alternate data streams.
        }
    }
}
