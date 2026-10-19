using System.Security.Cryptography;
using IntelliStorage.Core.IO;
using IntelliStorage.Core.Models;

namespace IntelliStorage.Core.Duplicates;

public sealed class DuplicateFinder
{
    private const int PartialHashSizeBytes = 64 * 1024;

    public Task<IReadOnlyList<DuplicateGroup>> FindAsync(
        IEnumerable<FileEntry> entries,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => Find(entries, cancellationToken), cancellationToken);
    }

    private static IReadOnlyList<DuplicateGroup> Find(
        IEnumerable<FileEntry> entries,
        CancellationToken cancellationToken)
    {
        var result = new List<DuplicateGroup>();

        var bySize = entries
            .GroupBy(e => e.SizeBytes)
            .Where(g => g.Count() > 1);

        foreach (var sizeGroup in bySize)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var byPartialHash = HashAndGroup(sizeGroup, PartialHashSizeBytes, cancellationToken);

            foreach (var partialGroup in byPartialHash.Values.Where(g => g.Count > 1))
            {
                var byFullHash = HashAndGroup(partialGroup, sizeLimitBytes: null, cancellationToken);

                foreach (var (hash, files) in byFullHash)
                {
                    if (files.Count > 1)
                        result.Add(new DuplicateGroup(hash, files));
                }
            }
        }

        return result;
    }

    private static Dictionary<string, List<FileEntry>> HashAndGroup(
        IEnumerable<FileEntry> files,
        int? sizeLimitBytes,
        CancellationToken cancellationToken)
    {
        var groups = new Dictionary<string, List<FileEntry>>();

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var hash = TryComputeHash(file.FullPath, sizeLimitBytes);
            if (hash is null)
                continue;

            if (!groups.TryGetValue(hash, out var list))
            {
                list = new List<FileEntry>();
                groups[hash] = list;
            }

            list.Add(file);
        }

        return groups;
    }

    private static string? TryComputeHash(string filePath, int? sizeLimitBytes)
    {
        try
        {
            if (File.GetAttributes(filePath).HasFlag(FileAttributes.Offline))
            {
                // Cloud-only placeholder (e.g. OneDrive Files On-Demand) — hashing it would force a
                // full download, so skip it instead of treating it as a duplicate candidate.
                return null;
            }

            using var reader = AccessTimeSafeReader.Open(filePath);
            var stream = reader.Stream;

            if (sizeLimitBytes is null)
            {
                var hashBytes = SHA256.HashData(stream);
                return Convert.ToHexString(hashBytes);
            }

            var buffer = new byte[Math.Min(sizeLimitBytes.Value, stream.Length)];
            stream.ReadExactly(buffer);
            return Convert.ToHexString(SHA256.HashData(buffer));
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
}
