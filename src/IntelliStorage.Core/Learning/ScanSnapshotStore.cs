using System.Globalization;
using System.Text;
using IntelliStorage.Core.IO;
using IntelliStorage.Core.Models;

namespace IntelliStorage.Core.Learning;

// Prediction: P(delete) from the model in force at scan time, or null if there was no model then.
public sealed record ScanSnapshot(FileFacts Facts, DateTime ScannedAtUtc, double? Prediction);

// Logs each scanned file's facts and prediction, so deletions are scored against earlier guesses.
public sealed class ScanSnapshotStore
{
    // Enough precision to sit either side of a 0.5 threshold without rewriting lines over float noise.
    private const string PredictionFormat = "0.####";

    private readonly object _lock = new();

    public ScanSnapshotStore(string directory)
    {
        Directory.CreateDirectory(directory);
        FilePath = Path.Combine(directory, "scan-snapshots.tsv");
    }

    public string FilePath { get; }

    // Returns how many files were written, i.e. were new or had changed since the previous scan.
    public int RecordScan(IEnumerable<ScanSnapshot> snapshots)
    {
        lock (_lock)
        {
            var known = Replay();
            var lines = new StringBuilder();
            var written = 0;

            foreach (var snapshot in snapshots)
            {
                var line = Format(snapshot);

                // Compared without the scan time, which changes every scan and means nothing on its own.
                if (known.TryGetValue(snapshot.Facts.Path, out var previous) && previous == Payload(line))
                    continue;

                known[snapshot.Facts.Path] = Payload(line);
                lines.Append(line);
                written++;
            }

            if (lines.Length > 0)
                AppendOnlyText.Append(FilePath, lines.ToString());

            return written;
        }
    }

    public IReadOnlyDictionary<string, ScanSnapshot> Load()
    {
        lock (_lock)
        {
            var result = new Dictionary<string, ScanSnapshot>(StringComparer.OrdinalIgnoreCase);

            foreach (var line in ReadLines())
            {
                if (Parse(line) is { } snapshot)
                    result[snapshot.Facts.Path] = snapshot;
            }

            return result;
        }
    }

    // The latest line per path, as raw text, for the change comparison in RecordScan.
    private Dictionary<string, string> Replay()
    {
        var state = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var line in ReadLines())
        {
            if (Parse(line) is { } snapshot)
                state[snapshot.Facts.Path] = Payload(line + '\n');
        }

        return state;
    }

    private IEnumerable<string> ReadLines()
    {
        if (!File.Exists(FilePath))
            return Array.Empty<string>();

        try
        {
            return File.ReadLines(FilePath, Encoding.UTF8).ToList();
        }
        catch (IOException)
        {
            return Array.Empty<string>();
        }
    }

    // Everything but the leading scan time, which is what "has this file changed" ignores.
    private static string Payload(string line)
    {
        var firstTab = line.IndexOf('\t');
        return firstTab < 0 ? line : line[(firstTab + 1)..];
    }

    private static string Format(ScanSnapshot snapshot)
    {
        var facts = snapshot.Facts;

        return new StringBuilder()
            .Append(snapshot.ScannedAtUtc.Ticks).Append('\t')
            .Append(facts.SizeBytes).Append('\t')
            .Append(facts.LastAccessTimeUtc.Ticks).Append('\t')
            .Append(facts.LastWriteTimeUtc.Ticks).Append('\t')
            .Append((int)facts.Categories).Append('\t')
            .Append(facts.HasDownloadSource ? 1 : 0).Append('\t')
            .Append(snapshot.Prediction?.ToString(PredictionFormat, CultureInfo.InvariantCulture) ?? string.Empty).Append('\t')
            .Append(facts.Path).Append('\n')
            .ToString();
    }

    // Returns null for a damaged or truncated line, so one bad record cannot hide the rest.
    private static ScanSnapshot? Parse(string line)
    {
        var parts = line.Split('\t', 8);
        if (parts.Length != 8 || parts[7].Length == 0)
            return null;

        if (!long.TryParse(parts[0], out var scanTicks) ||
            !long.TryParse(parts[1], out var sizeBytes) ||
            !long.TryParse(parts[2], out var accessTicks) ||
            !long.TryParse(parts[3], out var writeTicks) ||
            !int.TryParse(parts[4], out var categories) ||
            !int.TryParse(parts[5], out var downloaded))
        {
            return null;
        }

        double? prediction = null;
        if (parts[6].Length > 0)
        {
            if (!double.TryParse(parts[6], NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
                return null;

            prediction = parsed;
        }

        var path = parts[7];

        try
        {
            var facts = new FileFacts(
                path,
                sizeBytes,
                new DateTime(accessTicks, DateTimeKind.Utc),
                new DateTime(writeTicks, DateTimeKind.Utc),
                Path.GetExtension(path),
                (ScanCategory)categories,
                downloaded != 0);

            return new ScanSnapshot(facts, new DateTime(scanTicks, DateTimeKind.Utc), prediction);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null; // a tick count outside DateTime's range
        }
    }
}
