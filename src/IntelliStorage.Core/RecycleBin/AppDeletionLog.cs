using IntelliStorage.Core.IO;

namespace IntelliStorage.Core.RecycleBin;

// Paths the app deleted itself, excluded from the model's measurement.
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

    // Removes restored paths from the log.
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

    // The logged paths, upper-cased, which is how DeletionMatcher compares them.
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
