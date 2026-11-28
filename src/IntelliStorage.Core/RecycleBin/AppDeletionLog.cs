using IntelliStorage.Core.IO;

namespace IntelliStorage.Core.RecycleBin;

/// <summary>
/// The paths IntelliStorage itself moved to the Recycle Bin.
///
/// The model's accuracy is measured from the bin: a file found there is a deletion the user made, scored
/// against the prediction recorded before it. Deletions the app carried out on the model's own
/// recommendation look identical in the bin, and counting those would let the model mark its own homework —
/// it would score a near-perfect rate by recommending anything and having its own recommendations handed
/// back to it. So they are written down here and excluded from the measurement.
/// </summary>
public sealed class AppDeletionLog
{
    private readonly object _lock = new();

    public AppDeletionLog(string directory)
    {
        Directory.CreateDirectory(directory);
        FilePath = Path.Combine(directory, "app-deletions.tsv");
    }

    public string FilePath { get; }

    public void Append(IEnumerable<string> paths, DateTime deletedAtUtc)
    {
        var lines = string.Concat(paths
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => $"{deletedAtUtc.Ticks}\t{p}\n"));

        if (lines.Length == 0)
            return;

        lock (_lock)
            AppendOnlyText.Append(FilePath, lines);
    }

    /// <summary>
    /// Drops paths from the log, for files that were put back.
    ///
    /// Without this, undoing a deletion would leave the path excluded from the measurement for good: if the
    /// user later deleted that file themselves, the one case the model most wants to learn from would be
    /// thrown away as "ours". Rewrites the file, which is the one operation this log is not append-only for.
    /// </summary>
    public void Remove(IEnumerable<string> paths)
    {
        var dropped = new HashSet<string>(paths.Select(p => p.ToUpperInvariant()), StringComparer.Ordinal);
        if (dropped.Count == 0)
            return;

        lock (_lock)
        {
            if (!File.Exists(FilePath))
                return;

            var kept = ReadLines()
                .Where(line =>
                {
                    var parts = line.Split('\t', 2);
                    return parts.Length != 2 || !dropped.Contains(parts[1].ToUpperInvariant());
                })
                .ToList();

            var temporary = FilePath + ".tmp";
            File.WriteAllLines(temporary, kept);
            File.Move(temporary, FilePath, overwrite: true);
        }
    }

    /// <summary>The logged paths, upper-cased, which is how <see cref="DeletionMatcher"/> compares them.</summary>
    public IReadOnlyCollection<string> ReadAll()
    {
        lock (_lock)
        {
            if (!File.Exists(FilePath))
                return Array.Empty<string>();

            var paths = new HashSet<string>(StringComparer.Ordinal);

            foreach (var line in ReadLines())
            {
                var parts = line.Split('\t', 2);
                if (parts.Length == 2 && parts[1].Length > 0)
                    paths.Add(parts[1].ToUpperInvariant());
            }

            return paths;
        }
    }

    private IEnumerable<string> ReadLines()
    {
        try
        {
            return File.ReadLines(FilePath).ToList();
        }
        catch (IOException)
        {
            return Array.Empty<string>();
        }
    }
}
