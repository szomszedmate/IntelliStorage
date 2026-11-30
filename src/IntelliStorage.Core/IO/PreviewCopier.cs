namespace IntelliStorage.Core.IO;

// Makes temporary copies, so files can be opened without touching the originals.
public sealed class PreviewCopier(string previewDirectory)
{
    public string PreviewDirectory { get; } = previewDirectory;

    // Copies the file and returns the path of the copy (same file name, in its own sub-folder).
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

        // Keep the Mark of the Web, so downloaded documents still open in Protected View.
        CopyZoneIdentifier(sourcePath, copyPath);

        File.SetLastWriteTimeUtc(copyPath, writeTimeUtc);
        return copyPath;
    }

    // Best-effort removal of all previews. Copies still open in a viewer are left for next time.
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
