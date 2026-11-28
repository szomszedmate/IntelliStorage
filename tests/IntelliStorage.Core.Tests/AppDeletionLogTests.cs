using IntelliStorage.Core.Learning;
using IntelliStorage.Core.Models;
using IntelliStorage.Core.RecycleBin;

namespace IntelliStorage.Core.Tests;

public class AppDeletionLogTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "intellistorage-app-deletions-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // A leftover temp directory is not worth failing a test over.
        }
    }

    private static readonly DateTime Scanned = new(2026, 10, 20, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Deleted = new(2026, 10, 21, 10, 0, 0, DateTimeKind.Utc);

    private static FileFacts Facts(string path) =>
        new(path, 2048, Scanned.AddDays(-30), Scanned.AddDays(-40), Path.GetExtension(path), ScanCategory.Other, false);

    [Fact]
    public void WhatWasWrittenComesBack()
    {
        var log = new AppDeletionLog(_directory);

        log.Append(new[] { @"D:\junk\a.tmp", @"D:\junk\b.tmp" }, Deleted);

        var read = new AppDeletionLog(_directory).ReadAll();

        Assert.Equal(2, read.Count);
        Assert.Contains(@"D:\JUNK\A.TMP", read); // upper-cased, which is how the matcher compares paths
    }

    [Fact]
    public void SeveralDeletionRunsAccumulate()
    {
        var log = new AppDeletionLog(_directory);

        log.Append(new[] { @"D:\junk\a.tmp" }, Deleted);
        log.Append(new[] { @"D:\junk\b.tmp" }, Deleted.AddHours(1));

        Assert.Equal(2, log.ReadAll().Count);
    }

    [Fact]
    public void ReadingAnEmptyLogIsNotAnError()
    {
        Assert.Empty(new AppDeletionLog(_directory).ReadAll());
    }

    [Fact]
    public void APutBackFileStopsCountingAsOneOfOurs()
    {
        // Otherwise undoing a deletion would exclude that path from the measurement for good — including
        // the next time the user deletes it themselves, which is the case worth learning from.
        var log = new AppDeletionLog(_directory);
        log.Append(new[] { @"D:\junk\a.tmp", @"D:\junk\b.tmp" }, Deleted);

        log.Remove(new[] { @"d:\junk\A.TMP" }); // case is not how paths differ

        Assert.Equal(new[] { @"D:\JUNK\B.TMP" }, new AppDeletionLog(_directory).ReadAll());
    }

    [Fact]
    public void RemovingFromAnEmptyLogIsNotAnError()
    {
        new AppDeletionLog(_directory).Remove(new[] { @"D:\junk\a.tmp" });

        Assert.Empty(new AppDeletionLog(_directory).ReadAll());
    }

    [Fact]
    public void TheAppsOwnDeletionsAreLeftOutOfTheModelsScore()
    {
        // The model recommended these, the app carried them out, and they land in the bin looking exactly
        // like the user's own deletions. Counting them would let the model score itself: recommend
        // everything, have every recommendation handed back as a confirmed hit.
        var log = new AppDeletionLog(_directory);
        log.Append(new[] { @"D:\a\ours.zip" }, Deleted);

        var snapshots = new Dictionary<string, ScanSnapshot>(StringComparer.OrdinalIgnoreCase)
        {
            [@"D:\a\ours.zip"] = new(Facts(@"D:\a\ours.zip"), Scanned, 0.95),
            [@"D:\a\theirs.zip"] = new(Facts(@"D:\a\theirs.zip"), Scanned, 0.91),
        };

        var bin = new[]
        {
            new RecycleBinEntry(@"D:\a\ours.zip", 2048, Deleted),
            new RecycleBinEntry(@"D:\a\theirs.zip", 2048, Deleted),
        };

        var result = DeletionMatcher.Match(bin, snapshots, alreadyKnown: null, selfDeleted: log.ReadAll());

        // Only the user's own deletion is scored, and ours is not even counted as unjudgeable.
        Assert.Equal(@"D:\a\theirs.zip", result.Scored.Single().Path);
        Assert.Equal(0, result.Unscored);
    }
}
