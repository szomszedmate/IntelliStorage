using IntelliStorage.Core.Learning;
using IntelliStorage.Core.Models;
using IntelliStorage.Core.RecycleBin;

namespace IntelliStorage.Core.Tests;

public class DeletionOutcomeTests
{
    private static readonly DateTime Scanned = new(2026, 10, 20, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Deleted = new(2026, 10, 21, 10, 0, 0, DateTimeKind.Utc);

    private static FileFacts Facts(string path) =>
        new(path, 2048, Scanned.AddDays(-30), Scanned.AddDays(-40), Path.GetExtension(path), ScanCategory.Other, false);

    private static Dictionary<string, ScanSnapshot> Snapshots(params ScanSnapshot[] snapshots) =>
        snapshots.ToDictionary(s => s.Facts.Path, s => s, StringComparer.OrdinalIgnoreCase);

    private static RecycleBinEntry Binned(string path, DateTime? deletedAtUtc = null) =>
        new(path, 2048, deletedAtUtc ?? Deleted);

    // ----- matching -----

    [Fact]
    public void ADeletionIsScoredAgainstThePredictionMadeBeforeIt()
    {
        var snapshots = Snapshots(new ScanSnapshot(Facts(@"D:\a\old.zip"), Scanned, 0.82));

        var result = DeletionMatcher.Match(new[] { Binned(@"D:\a\old.zip") }, snapshots);

        Assert.Equal(0, result.Unscored);
        var outcome = Assert.Single(result.Scored);
        Assert.Equal(0.82, outcome.Prediction);
        Assert.True(outcome.WasPredicted);
    }

    [Fact]
    public void APredictionMadeAfterTheDeletionIsRefused()
    {
        // This is the whole point of storing the scan time: a guess made after the fact proves nothing.
        var snapshots = Snapshots(new ScanSnapshot(Facts(@"D:\a\old.zip"), Deleted.AddHours(1), 0.99));

        var result = DeletionMatcher.Match(new[] { Binned(@"D:\a\old.zip") }, snapshots);

        Assert.Empty(result.Scored);
        Assert.Equal(1, result.Unscored);
    }

    [Fact]
    public void AFileTheAppNeverScannedCannotBeScored()
    {
        var result = DeletionMatcher.Match(new[] { Binned(@"D:\never\seen.txt") }, Snapshots());

        Assert.Empty(result.Scored);
        Assert.Equal(1, result.Unscored);
    }

    [Fact]
    public void AFileScannedWhenThereWasNoModelCannotBeScored()
    {
        var snapshots = Snapshots(new ScanSnapshot(Facts(@"D:\a\early.txt"), Scanned, Prediction: null));

        var result = DeletionMatcher.Match(new[] { Binned(@"D:\a\early.txt") }, snapshots);

        Assert.Empty(result.Scored);
        Assert.Equal(1, result.Unscored);
    }

    [Fact]
    public void PathsAreMatchedWithoutRegardToCase()
    {
        var snapshots = Snapshots(new ScanSnapshot(Facts(@"D:\Projects\Report.docx"), Scanned, 0.7));

        var result = DeletionMatcher.Match(new[] { Binned(@"d:\projects\REPORT.DOCX") }, snapshots);

        Assert.Single(result.Scored);
    }

    [Fact]
    public void AnAlreadyRecordedDeletionIsNotCountedTwice()
    {
        var snapshots = Snapshots(new ScanSnapshot(Facts(@"D:\a\old.zip"), Scanned, 0.82));
        var known = new[] { new DeletionOutcome(@"D:\a\old.zip", Deleted, 0.82) };

        var result = DeletionMatcher.Match(new[] { Binned(@"D:\a\old.zip") }, snapshots, known);

        Assert.Empty(result.Scored);
        Assert.Equal(0, result.Unscored);
    }

    [Fact]
    public void TheSamePathDeletedAgainLaterIsANewObservation()
    {
        // Restore a file, delete it again: same path, different moment, and genuinely a second data point.
        var snapshots = Snapshots(new ScanSnapshot(Facts(@"D:\a\old.zip"), Scanned, 0.82));
        var known = new[] { new DeletionOutcome(@"D:\a\old.zip", Deleted, 0.82) };

        var result = DeletionMatcher.Match(
            new[] { Binned(@"D:\a\old.zip", Deleted.AddDays(3)) }, snapshots, known);

        Assert.Single(result.Scored);
    }

    // ----- the metric -----

    [Fact]
    public void TheRateIsTheShareOfDeletionsTheModelHadCalledDeletable()
    {
        var outcomes = new[]
        {
            new DeletionOutcome(@"D:\1", Deleted, 0.9),
            new DeletionOutcome(@"D:\2", Deleted, 0.6),
            new DeletionOutcome(@"D:\3", Deleted, 0.2),
            new DeletionOutcome(@"D:\4", Deleted, 0.5), // the threshold itself counts as "would delete"
        };

        var accuracy = DeletionAccuracy.From(outcomes);

        Assert.Equal(4, accuracy.Count);
        Assert.Equal(3, accuracy.Predicted);
        Assert.Equal(0.75, accuracy.PredictedRate);
        Assert.False(accuracy.HasEnoughData);
    }

    [Fact]
    public void APercentageIsOnlyOfferedOnceThereAreEnoughDeletions()
    {
        var enough = Enumerable.Range(0, DeletionAccuracy.MinDeletions)
            .Select(i => new DeletionOutcome($@"D:\{i}", Deleted, 0.9));

        Assert.True(DeletionAccuracy.From(enough).HasEnoughData);
        Assert.Equal(0, DeletionAccuracy.From(Array.Empty<DeletionOutcome>()).PredictedRate);
    }

    // ----- the durable log -----

    [Fact]
    public void OutcomesSurviveSavingAndReloading()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-outcome-test-");
        try
        {
            var store = new DeletionOutcomeStore(dir.FullName);
            store.Append(new[] { new DeletionOutcome(@"D:\Letöltések\a.zip", Deleted, 0.8125) });
            store.Append(new[] { new DeletionOutcome(@"D:\b.txt", Deleted.AddHours(2), 0.1) });

            var loaded = new DeletionOutcomeStore(dir.FullName).ReadAll();

            Assert.Equal(2, loaded.Count);
            Assert.Equal(@"D:\Letöltések\a.zip", loaded[0].Path);
            Assert.Equal(0.8125, loaded[0].Prediction);
            Assert.Equal(Deleted, loaded[0].DeletedAtUtc);
            Assert.False(loaded[1].WasPredicted);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void TheSameDeletionWrittenTwiceIsReadBackOnce()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-outcome-test-");
        try
        {
            var store = new DeletionOutcomeStore(dir.FullName);
            var outcome = new DeletionOutcome(@"D:\a.zip", Deleted, 0.8);

            store.Append(new[] { outcome });
            store.Append(new[] { outcome });

            Assert.Single(store.ReadAll());
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void ADamagedLineDoesNotHideTheRest()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-outcome-test-");
        try
        {
            var store = new DeletionOutcomeStore(dir.FullName);
            store.Append(new[] { new DeletionOutcome(@"D:\good.zip", Deleted, 0.8) });
            File.AppendAllText(store.FilePath, "not\ta\trecord\nnonsense\n");
            store.Append(new[] { new DeletionOutcome(@"D:\also-good.zip", Deleted, 0.3) });

            var loaded = store.ReadAll();

            Assert.Equal(new[] { @"D:\good.zip", @"D:\also-good.zip" }, loaded.Select(o => o.Path));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void ReadingAStoreThatWasNeverWrittenIsEmpty()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-outcome-test-");
        try
        {
            Assert.Empty(new DeletionOutcomeStore(dir.FullName).ReadAll());
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
