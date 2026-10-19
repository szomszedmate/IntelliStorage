using IntelliStorage.Core.IO;
using IntelliStorage.Core.Models;

namespace IntelliStorage.Core.Scanning;

public sealed class FileSystemScanner
{
    private const int ProgressReportInterval = 200;

    public Task<IReadOnlyList<FileEntry>> ScanAsync(
        string rootPath,
        IProgress<ScanProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(rootPath))
            throw new DirectoryNotFoundException($"The specified folder was not found: {rootPath}");

        return Task.Run(() => Scan(rootPath, progress, cancellationToken), cancellationToken);
    }

    private static IReadOnlyList<FileEntry> Scan(
        string rootPath,
        IProgress<ScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        var results = new List<FileEntry>();
        var directories = new Stack<string>();
        directories.Push(rootPath);
        var filesScanned = 0;

        while (directories.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var currentDirectory = directories.Pop();

            IEnumerable<string> subDirectories;
            IEnumerable<string> files;
            try
            {
                subDirectories = Directory.EnumerateDirectories(currentDirectory);
                files = Directory.EnumerateFiles(currentDirectory);
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }
            catch (IOException)
            {
                continue;
            }

            foreach (var subDirectory in subDirectories)
                directories.Push(subDirectory);

            foreach (var filePath in files)
            {
                cancellationToken.ThrowIfCancellationRequested();

                FileEntry? entry = TryCreateFileEntry(filePath);
                if (entry is null)
                    continue;

                results.Add(entry);
                filesScanned++;

                if (progress is not null && filesScanned % ProgressReportInterval == 0)
                    progress.Report(new ScanProgress(filesScanned, currentDirectory));
            }
        }

        progress?.Report(new ScanProgress(filesScanned, rootPath));
        return results;
    }

    private static FileEntry? TryCreateFileEntry(string filePath)
    {
        try
        {
            var info = new FileInfo(filePath);
            return new FileEntry(
                info.FullName,
                info.Length,
                info.LastAccessTimeUtc,
                info.LastWriteTimeUtc,
                info.Extension,
                TryReadDownloadSourceUrl(filePath, info.Attributes));
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static string? TryReadDownloadSourceUrl(string filePath, FileAttributes attributes)
    {
        if (attributes.HasFlag(FileAttributes.Offline))
        {
            // Cloud-only placeholder (e.g. OneDrive Files On-Demand) — opening it would force a download
            // of the whole file just to check its Zone.Identifier stream, so skip it.
            return null;
        }

        try
        {
            using var reader = AccessTimeSafeReader.Open(filePath, ":Zone.Identifier");
            using var text = new StreamReader(reader.Stream);

            while (text.ReadLine() is { } line)
            {
                if (line.StartsWith("HostUrl=", StringComparison.OrdinalIgnoreCase))
                    return line["HostUrl=".Length..];
            }

            return null;
        }
        catch (IOException)
        {
            // No Zone.Identifier stream (most files aren't downloads) or the file isn't on NTFS.
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}
