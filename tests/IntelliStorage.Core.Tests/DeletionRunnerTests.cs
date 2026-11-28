using IntelliStorage.Core.IO;
using IntelliStorage.Core.Safety;

namespace IntelliStorage.Core.Tests;

public class DeletionRunnerTests
{
    /// <summary>A pretend file system, so that a test of the deletion logic never deletes anything.</summary>
    private sealed class FakeFileSystem : IDeletableFileSystem
    {
        public HashSet<string> Existing { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Locked { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Refuses { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> Recycled { get; } = new();

        public bool Exists(string path) => Existing.Contains(path);

        public bool IsInUse(string path) => Locked.Contains(path);

        public void SendToRecycleBin(string path)
        {
            if (Refuses.Contains(path))
                throw new IOException("access denied");

            Recycled.Add(path);
        }
    }

    private static ProtectedPaths Protecting(params string[] roots) =>
        new(roots.Select(r => new ProtectedRoot(r, "a protected location")));

    private static (DeletionRunner Runner, FakeFileSystem Files) Setup(
        IEnumerable<string> existing,
        params string[] protectedRoots)
    {
        var files = new FakeFileSystem();
        foreach (var path in existing)
            files.Existing.Add(path);

        return (new DeletionRunner(Protecting(protectedRoots), files), files);
    }

    [Fact]
    public void AMarkedFileIsMovedToTheRecycleBin()
    {
        var (runner, files) = Setup(new[] { @"D:\junk\old.tmp" });

        var report = runner.Run(new[] { @"D:\junk\old.tmp" });

        Assert.Equal(new[] { @"D:\junk\old.tmp" }, files.Recycled);
        Assert.Equal(1, report.DeletedCount);
        Assert.Empty(report.Skipped);
    }

    [Fact]
    public void AProtectedPathIsRefusedWithoutTheFileSystemBeingTouched()
    {
        // The marks were made earlier, and the protected set can change in between — so the check is
        // repeated here rather than trusted.
        var (runner, files) = Setup(new[] { @"C:\Windows\System32\kernel32.dll" }, @"C:\Windows");

        var report = runner.Run(new[] { @"C:\Windows\System32\kernel32.dll" });

        Assert.Empty(files.Recycled);
        Assert.Equal(DeletionStatus.Protected, report.Results.Single().Status);
        Assert.Equal(0, report.DeletedCount);
    }

    [Fact]
    public void AFileAnotherProgramHasOpenIsSkipped()
    {
        var (runner, files) = Setup(new[] { @"D:\work\ledger.xlsx" });
        files.Locked.Add(@"D:\work\ledger.xlsx");

        var report = runner.Run(new[] { @"D:\work\ledger.xlsx" });

        Assert.Empty(files.Recycled);
        Assert.Equal(DeletionStatus.InUse, report.Results.Single().Status);
    }

    [Fact]
    public void AFileThatIsAlreadyGoneIsNotAnError()
    {
        var (runner, _) = Setup(Array.Empty<string>());

        var report = runner.Run(new[] { @"D:\junk\vanished.tmp" });

        Assert.Equal(DeletionStatus.Missing, report.Results.Single().Status);
    }

    [Fact]
    public void OneFailureDoesNotStopTheRest()
    {
        // A half-finished deletion the user cannot see the shape of is the worst outcome here.
        var (runner, files) = Setup(new[] { @"D:\a.tmp", @"D:\b.tmp", @"D:\c.tmp" });
        files.Refuses.Add(@"D:\b.tmp");

        var report = runner.Run(new[] { @"D:\a.tmp", @"D:\b.tmp", @"D:\c.tmp" });

        Assert.Equal(new[] { @"D:\a.tmp", @"D:\c.tmp" }, files.Recycled);
        Assert.Equal(2, report.DeletedCount);
        Assert.Equal(DeletionStatus.Failed, report.Skipped.Single().Status);
        Assert.Equal(3, report.Results.Count);
    }

    [Fact]
    public void OnlyTheFilesThatReallyWentAreReportedAsDeleted()
    {
        // These paths go into the log that keeps the app's own deletions out of the model's score, so a
        // path that only nearly got deleted must not appear among them.
        var (runner, files) = Setup(new[] { @"D:\a.tmp", @"D:\locked.tmp" }, @"C:\Windows");
        files.Locked.Add(@"D:\locked.tmp");

        var report = runner.Run(new[] { @"D:\a.tmp", @"D:\locked.tmp", @"C:\Windows\x.dll", @"D:\gone.tmp" });

        Assert.Equal(new[] { @"D:\a.tmp" }, report.DeletedPaths);
        Assert.Contains("1 file(s) moved to the Recycle Bin", report.Summary());
    }

    [Fact]
    public void TheSummarySaysWhatDidNotHappenAsWellAsWhatDid()
    {
        var (runner, files) = Setup(new[] { @"D:\a.tmp", @"D:\locked.tmp" }, @"C:\Windows");
        files.Locked.Add(@"D:\locked.tmp");

        var summary = runner.Run(new[] { @"D:\a.tmp", @"D:\locked.tmp", @"C:\Windows\x.dll" }).Summary();

        Assert.Contains("protected location", summary);
        Assert.Contains("in use by another program", summary);
    }
}
