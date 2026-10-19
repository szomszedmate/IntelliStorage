using IntelliStorage.Core.Learning;
using IntelliStorage.Core.Models;

namespace IntelliStorage.Core.Tests;

public class TrainingDataStoreTests
{
    private static readonly DateTime Now = new(2026, 10, 19, 12, 0, 0, DateTimeKind.Utc);

    private static TrainingExample Example(string path, bool wouldDelete, double? prediction = null, string stratum = "Temp", double weight = 1.0) =>
        new(
            Now,
            new FileFacts(path, 2048, Now.AddDays(-30), Now.AddDays(-60), ".zip", ScanCategory.Temp | ScanCategory.StaleFile, true),
            wouldDelete,
            prediction,
            stratum,
            weight);

    [Fact]
    public void ReadAll_ReturnsNothingWhenNothingWasSavedYet()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-store-test-");
        try
        {
            Assert.Empty(new TrainingDataStore(dir.FullName).ReadAll());
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void AppendThenReadAll_RoundTripsEveryField()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-store-test-");
        try
        {
            var store = new TrainingDataStore(dir.FullName);
            var original = Example(@"C:\x\a.zip", wouldDelete: true, prediction: 0.83, stratum: "Stale", weight: 2.5);

            store.Append(original);
            var loaded = Assert.Single(store.ReadAll());

            Assert.Equal(original, loaded);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Append_KeepsOrderAndPreservesNullPrediction()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-store-test-");
        try
        {
            var store = new TrainingDataStore(dir.FullName);
            store.Append(Example(@"C:\1.zip", wouldDelete: false, prediction: null));
            store.Append(Example(@"C:\2.zip", wouldDelete: true, prediction: 0.1));
            store.Append(Example(@"C:\3.zip", wouldDelete: true, prediction: 0.9));

            var loaded = store.ReadAll();

            Assert.Equal(new[] { @"C:\1.zip", @"C:\2.zip", @"C:\3.zip" }, loaded.Select(e => e.Facts.Path));
            Assert.Null(loaded[0].ModelPrediction);
            Assert.Equal(new[] { false, true, true }, loaded.Select(e => e.WouldDelete));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Examples_SurviveCreatingANewStoreOnTheSameDirectory()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-store-test-");
        try
        {
            new TrainingDataStore(dir.FullName).Append(Example(@"C:\kept.zip", wouldDelete: false));

            var loaded = new TrainingDataStore(dir.FullName).ReadAll();

            Assert.Equal(@"C:\kept.zip", Assert.Single(loaded).Facts.Path);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void ReadAll_SkipsUnreadableLinesInsteadOfLosingEverything()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-store-test-");
        try
        {
            var store = new TrainingDataStore(dir.FullName);
            store.Append(Example(@"C:\good1.zip", wouldDelete: true));
            File.AppendAllText(store.FilePath, "{ this is not valid json\n");
            File.AppendAllText(store.FilePath, "{\"capturedAtUtc\":\"2026-10-19T12:00:00Z\",\"facts\":{\"path\":\"C:\\\\half");
            store.Append(Example(@"C:\good2.zip", wouldDelete: false));

            var loaded = store.ReadAll();

            Assert.Equal(new[] { @"C:\good1.zip", @"C:\good2.zip" }, loaded.Select(e => e.Facts.Path));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Append_WritesOneLinePerExampleAsReadableText()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-store-test-");
        try
        {
            var store = new TrainingDataStore(dir.FullName);
            store.Append(Example(@"C:\a.zip", wouldDelete: true));
            store.Append(Example(@"C:\b.zip", wouldDelete: false));

            var lines = File.ReadAllLines(store.FilePath);

            Assert.Equal(2, lines.Length);
            Assert.Contains("Temp", lines[0]);      // flags are stored by name, not as an opaque number
            Assert.Contains("StaleFile", lines[0]);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
