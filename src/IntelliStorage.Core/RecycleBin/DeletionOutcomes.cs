using System.Globalization;
using System.Text;
using IntelliStorage.Core.IO;
using IntelliStorage.Core.Learning;

namespace IntelliStorage.Core.RecycleBin;

// A deletion by the user, with the prediction made before it.
public sealed record DeletionOutcome(string Path, DateTime DeletedAtUtc, double Prediction)
{
    public bool WasPredicted => DeletionPredictor.IsDelete(Prediction);
}

// Deletions matched to an earlier prediction, plus the count that could not be scored.
public sealed record DeletionMatchResult(IReadOnlyList<DeletionOutcome> Scored, int Unscored);

// Matches Recycle Bin entries with predictions made before the deletion.
public static class DeletionMatcher
{
    // Matches the deletions; paths the app deleted itself are skipped.
    public static DeletionMatchResult Match(
        IReadOnlyList<RecycleBinEntry> entries,
        IReadOnlyDictionary<string, ScanSnapshot> snapshots,
        IReadOnlyCollection<DeletionOutcome>? alreadyKnown = null,
        IReadOnlyCollection<string>? selfDeleted = null)
    {
        var known = new HashSet<(string Path, DateTime DeletedAtUtc)>();
        foreach (var outcome in alreadyKnown ?? Array.Empty<DeletionOutcome>())
            known.Add((outcome.Path.ToUpperInvariant(), outcome.DeletedAtUtc));

        var ours = selfDeleted is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : new HashSet<string>(selfDeleted, StringComparer.Ordinal);

        var scored = new List<DeletionOutcome>();
        var unscored = 0;

        foreach (var entry in entries)
        {
            if (known.Contains((entry.OriginalPath.ToUpperInvariant(), entry.DeletedAtUtc)))
                continue; // already recorded on an earlier pass

            // Not even counted as unscored: this is not an observation of the user's behaviour at all.
            if (ours.Contains(entry.OriginalPath.ToUpperInvariant()))
                continue;

            if (!snapshots.TryGetValue(entry.OriginalPath, out var snapshot) ||
                snapshot.Prediction is null ||
                snapshot.ScannedAtUtc > entry.DeletedAtUtc)
            {
                unscored++;
                continue;
            }

            scored.Add(new DeletionOutcome(entry.OriginalPath, entry.DeletedAtUtc, snapshot.Prediction.Value));
        }

        return new DeletionMatchResult(scored, unscored);
    }
}

// How many of the user's deletions the model had predicted.
public sealed record DeletionAccuracy(int Count, int Predicted)
{
    // Below this many observed deletions a percentage would say more about luck than about the model.
    public const int MinDeletions = 10;

    public bool HasEnoughData => Count >= MinDeletions;

    public double PredictedRate => Count == 0 ? 0 : (double)Predicted / Count;

    public static DeletionAccuracy From(IEnumerable<DeletionOutcome> outcomes)
    {
        int count = 0, predicted = 0;

        foreach (var outcome in outcomes)
        {
            count++;
            if (outcome.WasPredicted)
                predicted++;
        }

        return new DeletionAccuracy(count, predicted);
    }
}

// The durable log of observed deletions, kept even if the bin is emptied.
public sealed class DeletionOutcomeStore
{
    private readonly object _lock = new();

    public DeletionOutcomeStore(string directory)
    {
        Directory.CreateDirectory(directory);
        FilePath = Path.Combine(directory, "deletion-outcomes.tsv");
    }

    public string FilePath { get; }

    public void Append(IEnumerable<DeletionOutcome> outcomes)
    {
        var lines = new StringBuilder();

        foreach (var outcome in outcomes)
        {
            lines.Append(outcome.DeletedAtUtc.Ticks).Append('\t')
                .Append(outcome.Prediction.ToString("0.####", CultureInfo.InvariantCulture)).Append('\t')
                .Append(outcome.Path).Append('\n');
        }

        if (lines.Length == 0)
            return;

        lock (_lock)
            AppendOnlyText.Append(FilePath, lines.ToString());
    }

    public IReadOnlyList<DeletionOutcome> ReadAll()
    {
        lock (_lock)
        {
            if (!File.Exists(FilePath))
                return Array.Empty<DeletionOutcome>();

            var seen = new HashSet<(string, DateTime)>();
            var outcomes = new List<DeletionOutcome>();

            foreach (var line in ReadLines())
            {
                var parts = line.Split('\t', 3);
                if (parts.Length != 3 ||
                    parts[2].Length == 0 ||
                    !long.TryParse(parts[0], out var ticks) ||
                    !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var prediction))
                {
                    continue; // a truncated or damaged line must not hide the rest
                }

                DateTime deletedAtUtc;
                try
                {
                    deletedAtUtc = new DateTime(ticks, DateTimeKind.Utc);
                }
                catch (ArgumentOutOfRangeException)
                {
                    continue;
                }

                // The same deletion can be seen by several passes before its record is written.
                if (seen.Add((parts[2].ToUpperInvariant(), deletedAtUtc)))
                    outcomes.Add(new DeletionOutcome(parts[2], deletedAtUtc, prediction));
            }

            return outcomes;
        }
    }

    private IEnumerable<string> ReadLines()
    {
        try
        {
            return File.ReadLines(FilePath, Encoding.UTF8).ToList();
        }
        catch (IOException)
        {
            return Array.Empty<string>();
        }
    }
}
