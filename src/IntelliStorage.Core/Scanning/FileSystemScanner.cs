using IntelliStorage.Core.IO;
using IntelliStorage.Core.Models;

namespace IntelliStorage.Core.Scanning;

public sealed class FileSystemScanner
{
    private const int ProgressReportInterval = 200;

    public Task<IReadOnlyList<FileEntry>> ScanAsync(
        string rootPath,
        IProgress<ScanProgress>? progress = null,
        CancellationToken cancellationToken = default,
        ScanOptions? options = null)
    {
        if (!Directory.Exists(rootPath))
            throw new DirectoryNotFoundException($"The specified folder was not found: {rootPath}");

        return Task.Run(() => Scan(rootPath, progress, cancellationToken, options ?? ScanOptions.Everything), cancellationToken);
    }

    // Depth-first walk, or a random capped walk; junctions are never followed.
    private static IReadOnlyList<FileEntry> Scan(
        string rootPath,
        IProgress<ScanProgress>? progress,
        CancellationToken cancellationToken,
        ScanOptions options)
    {
        var results = new List<FileEntry>();
        var random = options.IsSampled ? new Random(options.Seed ?? Random.Shared.Next()) : null;

        // LIFO gives depth-first order; a sampled walk picks at random.
        var directories = new List<string> { rootPath };
        var filesScanned = 0;

        while (directories.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var last = directories.Count - 1;
            var index = random is null ? last : random.Next(directories.Count);
            var currentDirectory = directories[index];

            // Swap-remove: the order does not matter, so this is O(1).
            directories[index] = directories[last];
            directories.RemoveAt(last);

            IReadOnlyList<string> subDirectories;
            IReadOnlyList<string> files;
            try
            {
                // DirectoryInfo returns attributes with the listing, so junctions are spotted for free.
                subDirectories = new DirectoryInfo(currentDirectory)
                    .EnumerateDirectories()
                    .Where(directory => !directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    .Select(directory => directory.FullName)
                    .ToList();

                files = Directory.EnumerateFiles(currentDirectory).ToList();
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
            {
                if (options.SkipDirectory?.Invoke(subDirectory) != true)
                    directories.Add(subDirectory);
            }

            if (random is not null)
                files = Shuffle(files, random);

            foreach (var filePath in files)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (options.SkipFile?.Invoke(filePath) == true)
                    continue;

                FileEntry? entry = TryCreateFileEntry(filePath);
                if (entry is null)
                    continue;

                results.Add(entry);
                filesScanned++;

                if (progress is not null && filesScanned % ProgressReportInterval == 0)
                    progress.Report(new ScanProgress(filesScanned, currentDirectory));

                if (options.MaxFiles is { } limit && filesScanned >= limit)
                {
                    progress?.Report(new ScanProgress(filesScanned, currentDirectory));
                    return results;
                }
            }
        }

        progress?.Report(new ScanProgress(filesScanned, rootPath));
        return results;
    }

    private static IReadOnlyList<string> Shuffle(IReadOnlyList<string> items, Random random)
    {
        var copy = items.ToArray();

        for (var i = copy.Length - 1; i > 0; i--)
        {
            var j = random.Next(i + 1);
            (copy[i], copy[j]) = (copy[j], copy[i]);
        }

        return copy;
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
            // Cloud-only placeholder: reading it would download the whole file, so skip it.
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
