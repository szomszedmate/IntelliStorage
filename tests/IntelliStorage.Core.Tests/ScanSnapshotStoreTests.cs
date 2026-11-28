using IntelliStorage.Core.Learning;
using IntelliStorage.Core.Models;

namespace IntelliStorage.Core.Tests;

public class ScanSnapshotStoreTests
{
    private static readonly DateTime Scanned = new(2026, 10, 20, 10, 0, 0, DateTimeKind.Utc);

    private static ScanSnapshot Snapshot(
        string path,
        double? prediction = 0.4,
        long size = 2048,
        DateTime? scannedAtUtc = null,
        ScanCategory categories = ScanCategory.StaleFile,
        bool downloaded = false) =>
        new(
            new FileFacts(path, size, Scanned.AddDays(-200), Scanned.AddDays(-300),
                Path.GetExtension(path), categories, downloaded),
            scannedAtUtc ?? Scanned,
            prediction);

    private static T WithStore<T>(Func<ScanSnapshotStore, T> body)
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-snapshot-test-");
        try
        {
            return body(new ScanSnapshotStore(dir.FullName));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void EverythingAboutAFileSurvivesSavingAndReloading()
    {
        var loaded = WithStore(store =>
        {
            store.RecordScan(new[] { Snapshot(@"D:\Letöltések\telepítő.exe", 0.8125, size: 987_654_321, downloaded: true) });
            return store.Load();
        });

        var snapshot = Assert.Single(loaded).Value;

        Assert.Equal(@"D:\Letöltések\telepítő.exe", snapshot.Facts.Path);
        Assert.Equal(987_654_321, snapshot.Facts.SizeBytes);
        Assert.Equal(".exe", snapshot.Facts.Extension);
        Assert.Equal(ScanCategory.StaleFile, snapshot.Facts.Categories);
        Assert.True(snapshot.Facts.HasDownloadSource);
        Assert.Equal(Scanned, snapshot.ScannedAtUtc);
        Assert.Equal(0.8125, snapshot.Prediction);
    }

    [Fact]
    public void AFileScannedWithNoModelIsStoredWithoutAPrediction()
    {
        var loaded = WithStore(store =>
        {
            store.RecordScan(new[] { Snapshot(@"D:\a.txt", prediction: null) });
            return store.Load();
        });

        Assert.Null(Assert.Single(loaded).Value.Prediction);
    }

    [Fact]
    public void RescanningAnUnchangedFolderWritesNothing()
    {
        var written = WithStore(store =>
        {
            var files = new[] { Snapshot(@"D:\a.txt"), Snapshot(@"D:\b.txt") };

            var first = store.RecordScan(files);
            var second = store.RecordScan(files);
            var third = store.RecordScan(files.Select(f => f with { ScannedAtUtc = Scanned.AddDays(1) }).ToList());

            return (first, second, third);
        });

        Assert.Equal(2, written.first);
        Assert.Equal(0, written.second);

        // A later scan time alone is not a change: it would otherwise rewrite every file on every scan.
        Assert.Equal(0, written.third);
    }

    [Fact]
    public void AChangedFileIsWrittenAgainAndTheLatestRecordWins()
    {
        var result = WithStore(store =>
        {
            store.RecordScan(new[] { Snapshot(@"D:\a.txt", size: 100) });
            var written = store.RecordScan(new[]
            {
                Snapshot(@"D:\a.txt", size: 200, scannedAtUtc: Scanned.AddDays(1)),
            });

            return (written, store.Load());
        });

        Assert.Equal(1, result.written);
        Assert.Equal(200, Assert.Single(result.Item2).Value.Facts.SizeBytes);
    }

    [Fact]
    public void ARetrainedModelCountsAsAChange()
    {
        // The prediction is part of the record, so a new model has to be written down to be measurable later.
        var written = WithStore(store =>
        {
            store.RecordScan(new[] { Snapshot(@"D:\a.txt", prediction: 0.4) });
            return store.RecordScan(new[] { Snapshot(@"D:\a.txt", prediction: 0.9) });
        });

        Assert.Equal(1, written);
    }

    [Fact]
    public void TinyFloatDifferencesInThePredictionAreNotAChange()
    {
        var written = WithStore(store =>
        {
            store.RecordScan(new[] { Snapshot(@"D:\a.txt", prediction: 0.400000001) });
            return store.RecordScan(new[] { Snapshot(@"D:\a.txt", prediction: 0.400000002) });
        });

        Assert.Equal(0, written);
    }

    [Fact]
    public void ADamagedLineDoesNotHideTheRest()
    {
        var loaded = WithStore(store =>
        {
            store.RecordScan(new[] { Snapshot(@"D:\good.txt") });
            File.AppendAllText(store.FilePath, "garbage\nalso\tnot\tvalid\n");
            store.RecordScan(new[] { Snapshot(@"D:\also-good.txt") });

            return store.Load();
        });

        Assert.Equal(
            new[] { @"D:\also-good.txt", @"D:\good.txt" },
            loaded.Keys.OrderBy(k => k));
    }

    [Fact]
    public void LoadingAStoreThatWasNeverWrittenIsEmpty()
    {
        Assert.Empty(WithStore(store => store.Load()));
    }

    [Fact]
    public void AnInterruptedWriteDoesNotSwallowTheNextRecord()
    {
        var loaded = WithStore(store =>
        {
            store.RecordScan(new[] { Snapshot(@"D:\first.txt") });

            // A crash can leave the last line without its newline.
            var text = File.ReadAllText(store.FilePath);
            File.WriteAllText(store.FilePath, text.TrimEnd('\n'));

            store.RecordScan(new[] { Snapshot(@"D:\second.txt") });
            return store.Load();
        });

        Assert.Equal(2, loaded.Count);
    }
}
