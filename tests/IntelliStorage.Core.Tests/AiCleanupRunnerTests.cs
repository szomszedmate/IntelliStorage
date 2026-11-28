using IntelliStorage.Core.IO;
using IntelliStorage.Core.Learning;
using IntelliStorage.Core.Safety;

namespace IntelliStorage.Core.Tests;

/// <summary>
/// The runner walks a real folder, but every deletion goes through a pretend file system — nothing in here
/// deletes anything.
/// </summary>
public class AiCleanupRunnerTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("intellistorage-cleanup-");
    private readonly string _system;

    public AiCleanupRunnerTests()
    {
        _system = Directory.CreateDirectory(Path.Combine(_root.FullName, "SystemLike")).FullName;
        File.WriteAllText(Path.Combine(_system, "kernel-like.dat"), "x");

        var mine = Directory.CreateDirectory(Path.Combine(_root.FullName, "Mine")).FullName;
        for (var i = 0; i < 5; i++)
            File.WriteAllText(Path.Combine(mine, $"junk{i}.tmp"), "x");

        File.WriteAllText(Path.Combine(mine, "keep-me.docx"), "x");
    }

    public void Dispose()
    {
        try
        {
            _root.Delete(recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private sealed class FakeFileSystem : IDeletableFileSystem
    {
        public HashSet<string> Locked { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> Recycled { get; } = new();

        public bool Exists(string path) => File.Exists(path);

        public bool IsInUse(string path) => Locked.Contains(Path.GetFileName(path));

        public void SendToRecycleBin(string path) => Recycled.Add(path);
    }

    private ProtectedPaths Protecting() =>
        new(new[] { new ProtectedRoot(_system, "the Windows system folder") });

    /// <summary>Scores by extension, so a test can say exactly which files the network is sure about.</summary>
    private static double? ScoreByExtension(FileFacts facts, DateTime _) => facts.Extension.ToLowerInvariant() switch
    {
        ".tmp" => 0.95,
        ".docx" => 0.05,
        ".dat" => 1.0,   // the protected one: scored high on purpose, to prove the score does not decide
        _ => null,
    };

    private (AiCleanupReport Report, FakeFileSystem Files) Run(
        CleanupPolicy policy,
        Func<FileFacts, DateTime, double?>? predict = null,
        CancellationToken cancellationToken = default,
        FakeFileSystem? files = null)
    {
        files ??= new FakeFileSystem();
        var runner = new AiCleanupRunner(Protecting(), files, predict ?? ScoreByExtension);

        return (runner.Run(_root.FullName, policy, progress: null, cancellationToken), files);
    }

    [Fact]
    public void ItDeletesWhatTheNetworkIsSureAboutAndLeavesTheRest()
    {
        var (report, files) = Run(new CleanupPolicy(100));

        Assert.Equal(5, report.DeletedCount);
        Assert.All(files.Recycled, path => Assert.EndsWith(".tmp", path));
        Assert.DoesNotContain(files.Recycled, path => path.EndsWith("keep-me.docx"));
    }

    [Fact]
    public void AProtectedFileIsNotDeletedHoweverSureTheNetworkIs()
    {
        // Scored 1.0 above. The protected-location check is not a tie-breaker the model can outvote.
        var (report, files) = Run(new CleanupPolicy(100));

        Assert.DoesNotContain(files.Recycled, path => path.Contains("SystemLike"));
        Assert.DoesNotContain(files.Recycled, path => path.EndsWith("kernel-like.dat"));

        // Pruned from the walk, so it is not even among the files considered.
        Assert.Equal(6, report.FilesConsidered);
    }

    [Fact]
    public void AtZeroAggressivityNothingIsTouchedAndNothingIsEvenScanned()
    {
        var (report, files) = Run(new CleanupPolicy(0));

        Assert.Empty(files.Recycled);
        Assert.Equal(0, report.FilesConsidered);
        Assert.Equal(0, report.Marked);
    }

    [Fact]
    public void ACautiousSettingDeletesLessThanAnAggressiveOne()
    {
        // 0.95 clears a 50 setting (0.75 needed) but not a 10 one (0.95 needed... just).
        var cautious = Run(new CleanupPolicy(5)).Report;
        var eager = Run(new CleanupPolicy(100)).Report;

        Assert.True(cautious.Marked < eager.Marked, $"{cautious.Marked} should be fewer than {eager.Marked}");
    }

    [Fact]
    public void AFileWithNoOpinionIsLeftAlone()
    {
        var (report, files) = Run(new CleanupPolicy(100), predict: (_, _) => null);

        Assert.Empty(files.Recycled);
        Assert.Equal(0, report.Marked);
        Assert.Equal(6, report.FilesConsidered);
    }

    [Fact]
    public void AFileAnotherProgramHasOpenIsSkippedAndReported()
    {
        var files = new FakeFileSystem();
        files.Locked.Add("junk2.tmp");

        var (report, _) = Run(new CleanupPolicy(100), files: files);

        Assert.Equal(4, report.DeletedCount);
        Assert.Contains(report.Deletion.Skipped, r => r.Status == DeletionStatus.InUse);
        Assert.DoesNotContain(files.Recycled, path => path.EndsWith("junk2.tmp"));
    }

    [Fact]
    public void StoppingItLeavesAKnownState()
    {
        // Everything before the stop is deleted and reported; nothing after it was touched.
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var (report, files) = Run(new CleanupPolicy(100), cancellationToken: cancellation.Token);

        Assert.True(report.WasCancelled);
        Assert.Empty(files.Recycled);
        Assert.Contains("Stopped", report.Summary());
    }

    [Fact]
    public void TheReportSaysWhatWasLookedAtAndWhatWasMarked()
    {
        var report = Run(new CleanupPolicy(100)).Report;

        Assert.Equal(6, report.FilesConsidered);
        Assert.Equal(5, report.Marked);
        Assert.Equal(5, report.DeletedPaths.Count);
        Assert.Contains("Looked at 6 files", report.Summary());
        Assert.Contains("marked 5", report.Summary());
    }

    [Fact]
    public void AMissingFolderIsAnErrorRatherThanAnEmptyRun()
    {
        var runner = new AiCleanupRunner(Protecting(), new FakeFileSystem(), ScoreByExtension);

        Assert.Throws<DirectoryNotFoundException>(() => runner.Run(
            Path.Combine(_root.FullName, "not-there"),
            new CleanupPolicy(100)));
    }

    /// <summary>
    /// Reports on the calling thread. <see cref="Progress{T}"/> posts to a synchronisation context, which a
    /// test does not have, so its callbacks would arrive after the assertions.
    /// </summary>
    private sealed class SynchronousProgress<T> : IProgress<T>
    {
        public List<T> Reports { get; } = new();

        public void Report(T value) => Reports.Add(value);
    }

    [Fact]
    public void ProgressIsReportedThroughEveryPhaseOfTheRun()
    {
        // A run that reports nothing would leave the window silent for minutes.
        var progress = new SynchronousProgress<AiCleanupProgress>();
        var runner = new AiCleanupRunner(Protecting(), new FakeFileSystem(), ScoreByExtension);

        runner.Run(_root.FullName, new CleanupPolicy(100), progress);

        var phases = progress.Reports.Select(r => r.Phase).Distinct().ToList();

        Assert.Contains("Scanning", phases);
        Assert.Contains("Asking the network", phases);
        Assert.Contains("Deleting", phases);

        // The last word is how many actually went.
        Assert.Equal(5, progress.Reports.Last(r => r.Phase == "Deleting").Deleted);
    }
}
