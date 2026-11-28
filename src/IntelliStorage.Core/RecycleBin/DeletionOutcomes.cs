using System.Globalization;
using System.Text;
using IntelliStorage.Core.IO;
using IntelliStorage.Core.Learning;

namespace IntelliStorage.Core.RecycleBin;

/// <summary>
/// A deletion the user made themselves, paired with what the model had said about the file beforehand.
/// </summary>
/// <param name="Prediction">P(delete) recorded at a scan that happened before <paramref name="DeletedAtUtc"/>.</param>
public sealed record DeletionOutcome(string Path, DateTime DeletedAtUtc, double Prediction)
{
    public bool WasPredicted => DeletionPredictor.IsDelete(Prediction);
}

/// <param name="Scored">Deletions matched to a prediction that predated them.</param>
/// <param name="Unscored">Deletions that could not be judged: never scanned, no model at the time, or scanned only afterwards.</param>
public sealed record DeletionMatchResult(IReadOnlyList<DeletionOutcome> Scored, int Unscored);

/// <summary>
/// Pairs what is in the Recycle Bin with the predictions recorded before those files were deleted.
///
/// The one rule that makes the result worth anything: a prediction only counts if the scan that produced it
/// happened <em>before</em> the deletion. Scoring a file against a guess made afterwards would be the same
/// mistake as letting a held-out label into the training inputs — the number would look good and mean nothing.
/// </summary>
public static class DeletionMatcher
{
    /// <param name="selfDeleted">
    /// Paths IntelliStorage deleted itself, upper-cased (see <see cref="AppDeletionLog"/>). Excluded
    /// outright: they were deleted on the model's own recommendation, so scoring them would measure the
    /// model against itself.
    /// </param>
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

/// <summary>
/// How much of the user's real deleting the model had already anticipated. This is a one-sided measure on
/// purpose: the bin shows deletions and nothing else, so it says how many deletions were foreseen and
/// cannot say anything about files the user chose to keep.
/// </summary>
public sealed record DeletionAccuracy(int Count, int Predicted)
{
    /// <summary>Below this many observed deletions a percentage would say more about luck than about the model.</summary>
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

/// <summary>
/// The durable record of observed deletions.
///
/// The Recycle Bin is only a source of events: emptying it, or restoring a file, erases what was there. The
/// outcomes are therefore appended to a log of their own, so the measurement survives both.
/// </summary>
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
