using IntelliStorage.Core.Analysis;
using IntelliStorage.Core.Learning;
using IntelliStorage.Core.Scanning;

namespace IntelliStorage.Core.Tests;

/// <summary>The same chain the AI tab runs when you press Train, on real files.</summary>
public class TrainingPipelineTests
{
    private static readonly DateTime OldAccessTimeUtc = new(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private static async Task<(TrainingSession session, TrainingDataStore store)> StartAsync(string folder, string dataDirectory)
    {
        var entries = await new FileSystemScanner().ScanAsync(folder);
        var facts = new AnalysisEngine().Analyze(entries).Select(FileFacts.From).ToList();

        var store = new TrainingDataStore(dataDirectory);
        var alreadyLabeled = store.ReadAll().Select(e => e.Facts.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);

        return (new TrainingSession(new StratifiedSampler(facts, alreadyLabeled, new Random(5)), store), store);
    }

    private static void MakeFile(string path, string content = "content", bool download = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        if (download)
            File.WriteAllText(path + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=https://example.com/x\r\n");
        File.SetLastAccessTimeUtc(path, OldAccessTimeUtc);
    }

    [Fact]
    public async Task TrainingOnARealFolder_SavesEveryDecision_AndSkipsAreNotLabels()
    {
        var root = Directory.CreateTempSubdirectory("intellistorage-pipeline-test-");
        var data = Directory.CreateTempSubdirectory("intellistorage-pipeline-data-");
        try
        {
            MakeFile(Path.Combine(root.FullName, "Temp", "a.tmp"));
            MakeFile(Path.Combine(root.FullName, "docs", "b.pdf"));
            MakeFile(Path.Combine(root.FullName, "docs", "c.pdf"), download: true);
            MakeFile(Path.Combine(root.FullName, "d.zip"));

            var (session, store) = await StartAsync(root.FullName, data.FullName);

            session.Decide(wouldDelete: true);
            session.Decide(wouldDelete: false);
            session.Skip();
            session.Decide(wouldDelete: true);

            Assert.True(session.IsFinished);
            Assert.Equal((2, 1, 1), (session.WouldDeleteCount, session.KeptCount, session.SkippedCount));

            var saved = store.ReadAll();
            Assert.Equal(3, saved.Count);                       // the skipped file left no label
            Assert.Equal(3, saved.Select(e => e.Facts.Path).Distinct().Count());
            Assert.All(saved, e => Assert.False(string.IsNullOrEmpty(e.Stratum)));
            Assert.All(saved, e => Assert.True(e.SamplingWeight > 0));
        }
        finally
        {
            root.Delete(recursive: true);
            data.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ANewSession_NeverOffersFilesThatAreAlreadyLabeled()
    {
        var root = Directory.CreateTempSubdirectory("intellistorage-pipeline-test-");
        var data = Directory.CreateTempSubdirectory("intellistorage-pipeline-data-");
        try
        {
            for (var i = 0; i < 6; i++)
                MakeFile(Path.Combine(root.FullName, $"file{i}.txt"));

            var (first, _) = await StartAsync(root.FullName, data.FullName);
            var labeledInFirst = new List<string>();
            for (var i = 0; i < 4; i++)
            {
                labeledInFirst.Add(first.Current!.Facts.Path);
                first.Decide(wouldDelete: false);
            }

            var (second, _) = await StartAsync(root.FullName, data.FullName);
            var offered = new List<string>();
            while (!second.IsFinished)
            {
                offered.Add(second.Current!.Facts.Path);
                second.Skip();
            }

            Assert.Equal(2, offered.Count);
            Assert.Empty(offered.Intersect(labeledInFirst, StringComparer.OrdinalIgnoreCase));
        }
        finally
        {
            root.Delete(recursive: true);
            data.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Training_DoesNotTouchTheFilesItShows()
    {
        var root = Directory.CreateTempSubdirectory("intellistorage-pipeline-test-");
        var data = Directory.CreateTempSubdirectory("intellistorage-pipeline-data-");
        try
        {
            var path = Path.Combine(root.FullName, "downloaded.zip");
            MakeFile(path, download: true);
            var writeBefore = File.GetLastWriteTimeUtc(path);

            var (session, _) = await StartAsync(root.FullName, data.FullName);
            session.Decide(wouldDelete: true);

            // Check the times first: reading the content below would itself change the access time.
            Assert.Equal(OldAccessTimeUtc, File.GetLastAccessTimeUtc(path));
            Assert.Equal(writeBefore, File.GetLastWriteTimeUtc(path));
            Assert.True(File.Exists(path));
            Assert.Equal("content", await File.ReadAllTextAsync(path));
        }
        finally
        {
            root.Delete(recursive: true);
            data.Delete(recursive: true);
        }
    }
}
