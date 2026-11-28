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

    /// <remarks>
    /// Two walks in one. Uncapped, it is the depth-first walk of the whole tree that the analysis needs.
    /// Capped (<see cref="ScanOptions.MaxFiles"/>), it stops early — and then the order matters: a
    /// depth-first walk cut short returns the first few thousand files of one branch, which is a sample of
    /// one corner of the disk and nothing like the disk. So a capped walk picks the next directory at
    /// random and shuffles the files inside it.
    ///
    /// Worth being clear about what that is: a random walk stopped early, spread across the tree, but not
    /// a uniform random sample of it — directories with few files are over-represented, because a
    /// directory is picked before a file in it is. Getting a truly uniform sample would mean enumerating
    /// everything first, which is the cost this is here to avoid.
    ///
    /// Neither walk follows a junction or a directory symlink, and the reasons are not cosmetic.
    /// <c>C:\Users\All Users</c> points at <c>C:\ProgramData</c>, so following it would walk a protected
    /// tree under a path that does not look protected — and would hand back every file in it twice, under
    /// two names, which the duplicate finder would then correctly report as identical content and
    /// recommend deleting. Junction cycles would also never terminate. A file behind a link is still
    /// reached by scanning the place it really lives.
    /// </remarks>
    private static IReadOnlyList<FileEntry> Scan(
        string rootPath,
        IProgress<ScanProgress>? progress,
        CancellationToken cancellationToken,
        ScanOptions options)
    {
        var results = new List<FileEntry>();
        var random = options.IsSampled ? new Random(options.Seed ?? Random.Shared.Next()) : null;

        // A list rather than a stack: a sampled walk takes from it at random, and LIFO is what makes an
        // uncapped walk depth-first instead of breadth-first, which keeps its memory use down.
        var directories = new List<string> { rootPath };
        var filesScanned = 0;

        while (directories.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var last = directories.Count - 1;
            var index = random is null ? last : random.Next(directories.Count);
            var currentDirectory = directories[index];

            // Swap the last one into the gap instead of shifting everything after it. The order of what is
            // left does not matter: an uncapped walk always takes the last, a sampled one always a random.
            directories[index] = directories[last];
            directories.RemoveAt(last);

            IReadOnlyList<string> subDirectories;
            IReadOnlyList<string> files;
            try
            {
                // DirectoryInfo rather than the string overload: the attributes come back with the
                // enumeration, so recognising a junction costs nothing extra.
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
