using IntelliStorage.Core.Learning;
using IntelliStorage.Core.Models;

namespace IntelliStorage.Core.Tests;

public class TrainingSessionTests
{
    private static readonly DateTime Now = new(2026, 10, 19, 12, 0, 0, DateTimeKind.Utc);

    private static FileFacts File(string path, ScanCategory categories = ScanCategory.Other) =>
        new(path, 1000, Now, Now, ".txt", categories, false);

    private static (TrainingSession session, TrainingDataStore store, DirectoryInfo dir) Create(params FileFacts[] files)
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-session-test-");
        var store = new TrainingDataStore(dir.FullName);
        var session = new TrainingSession(new StratifiedSampler(files, random: new Random(1)), store, () => Now);
        return (session, store, dir);
    }

    [Fact]
    public void NewSession_OffersAFileImmediately()
    {
        var (session, _, dir) = Create(File(@"C:\a.txt"));
        try
        {
            Assert.NotNull(session.Current);
            Assert.False(session.IsFinished);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Decide_SavesTheLabelTogetherWithStratumAndWeight_AndMovesOn()
    {
        var (session, store, dir) = Create(File(@"C:\a.txt", ScanCategory.Temp), File(@"C:\b.txt"));
        try
        {
            var first = session.Current!;

            var saved = session.Decide(wouldDelete: true);

            Assert.True(saved.WouldDelete);
            Assert.Equal(first.Facts, saved.Facts);
            Assert.Equal(first.Stratum, saved.Stratum);
            Assert.Equal(first.SamplingWeight, saved.SamplingWeight);
            Assert.Equal(Now, saved.CapturedAtUtc);
            Assert.Null(saved.ModelPrediction); // there is no model yet
            Assert.Equal(saved, Assert.Single(store.ReadAll()));
            Assert.NotEqual(first.Facts.Path, session.Current!.Facts.Path);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Skip_SavesNothing_ButIsCounted()
    {
        var (session, store, dir) = Create(File(@"C:\a.txt"), File(@"C:\b.txt"));
        try
        {
            session.Skip();

            Assert.Empty(store.ReadAll());
            Assert.Equal(1, session.SkippedCount);
            Assert.NotNull(session.Current);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Counters_TrackKeepWouldDeleteAndSkip()
    {
        var (session, _, dir) = Create(File(@"C:\1.txt"), File(@"C:\2.txt"), File(@"C:\3.txt"), File(@"C:\4.txt"));
        try
        {
            session.Decide(wouldDelete: false);
            session.Decide(wouldDelete: true);
            session.Decide(wouldDelete: true);
            session.Skip();

            Assert.Equal(1, session.KeptCount);
            Assert.Equal(2, session.WouldDeleteCount);
            Assert.Equal(1, session.SkippedCount);
            Assert.True(session.IsFinished);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void WhenFilesRunOut_TheSessionFinishesAndRefusesFurtherDecisions()
    {
        var (session, _, dir) = Create(File(@"C:\only.txt"));
        try
        {
            session.Decide(wouldDelete: false);

            Assert.True(session.IsFinished);
            Assert.Null(session.Current);
            Assert.Throws<InvalidOperationException>(() => session.Decide(wouldDelete: true));
            Assert.Throws<InvalidOperationException>(() => session.Skip());
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Decide_StaysOnTheSameFileWhenSavingFails()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-session-test-");
        try
        {
            var store = new TrainingDataStore(dir.FullName);
            var session = new TrainingSession(
                new StratifiedSampler(new[] { File(@"C:\a.txt"), File(@"C:\b.txt") }, random: new Random(1)),
                store,
                () => Now);
            var current = session.Current;

            // Holding the file open without sharing makes the next append fail.
            using (new FileStream(store.FilePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.ThrowsAny<IOException>(() => session.Decide(wouldDelete: true));
            }

            Assert.Same(current, session.Current);
            Assert.Equal(0, session.WouldDeleteCount);
            Assert.Empty(store.ReadAll());
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
