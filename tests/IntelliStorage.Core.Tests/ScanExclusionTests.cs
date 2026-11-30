using IntelliStorage.Core.Models;
using IntelliStorage.Core.Safety;
using IntelliStorage.Core.Scanning;

namespace IntelliStorage.Core.Tests;

public class ScanExclusionTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("intellistorage-scan-skip-");
    private readonly string _system;
    private readonly string _mine;

    public ScanExclusionTests()
    {
        _system = Directory.CreateDirectory(Path.Combine(_root.FullName, "WindowsLike")).FullName;
        _mine = Directory.CreateDirectory(Path.Combine(_root.FullName, "Mine")).FullName;

        // Something deep under the protected folder, to show the whole branch goes.
        var deep = Directory.CreateDirectory(Path.Combine(_system, "System32", "drivers"));

        File.WriteAllText(Path.Combine(_system, "explorer.exe"), "x");
        File.WriteAllText(Path.Combine(deep.FullName, "etc-hosts"), "x");

        for (var i = 0; i < 20; i++)
            File.WriteAllText(Path.Combine(_mine, $"notes{i}.txt"), "x");

        // Sitting directly in the root, the way pagefile.sys sits in C:\.
        File.WriteAllText(Path.Combine(_root.FullName, "pagefile.sys"), "x");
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

    private Task<IReadOnlyList<FileEntry>> Scan(ScanOptions options) =>
        new FileSystemScanner().ScanAsync(_root.FullName, progress: null, cancellationToken: default, options);

    [Fact]
    public async Task ASkippedDirectoryTakesEverythingUnderItWithIt()
    {
        var entries = await Scan(new ScanOptions(SkipDirectory: path => path.Contains("WindowsLike", StringComparison.OrdinalIgnoreCase)));

        Assert.DoesNotContain(entries, e => e.FullPath.Contains("WindowsLike"));
        Assert.DoesNotContain(entries, e => e.FullPath.EndsWith("etc-hosts"));
        Assert.Equal(21, entries.Count); // the 20 of mine, plus pagefile.sys
    }

    [Fact]
    public async Task ASkippedFileIsLeftOutWithoutItsFolderBeing()
    {
        var entries = await Scan(new ScanOptions(SkipFile: path => path.EndsWith("pagefile.sys", StringComparison.OrdinalIgnoreCase)));

        Assert.DoesNotContain(entries, e => e.FullPath.EndsWith("pagefile.sys"));
        Assert.Contains(entries, e => e.FullPath.EndsWith("notes0.txt"));
    }

    [Fact]
    public async Task WithNoSkipEverythingIsStillReturned()
    {
        // The analysis tab depends on this: a protected file is still worth listing, only not deleting.
        var entries = await Scan(ScanOptions.Everything);

        Assert.Equal(23, entries.Count);
        Assert.Contains(entries, e => e.FullPath.EndsWith("pagefile.sys"));
        Assert.Contains(entries, e => e.FullPath.EndsWith("explorer.exe"));
    }

    // ----- what the training tab actually passes -----

    private ProtectedPaths ProtectedLikeAMachine() => new(
        new[] { new ProtectedRoot(_system, "the Windows system folder") },
        systemDriveRoot: _root.FullName);

    [Fact]
    public async Task TheTrainingFilterLeavesOutSystemFoldersAndTheDriveRootsOwnFiles()
    {
        // Protected files are not worth a training card.
        var paths = ProtectedLikeAMachine();

        var entries = await Scan(new ScanOptions(
            SkipDirectory: path => !paths.AllowsDirectoryContents(path),
            SkipFile: path => !paths.Allows(path)));

        Assert.All(entries, e => Assert.True(paths.Allows(e.FullPath), e.FullPath));
        Assert.Equal(20, entries.Count);
        Assert.DoesNotContain(entries, e => e.FullPath.EndsWith("pagefile.sys"));
        Assert.DoesNotContain(entries, e => e.FullPath.Contains("WindowsLike"));
    }

    [Fact]
    public async Task AJunctionIsNotFollowed()
    {
        // Junctions (like C:\Users\All Users) must not be followed.
        var target = Path.Combine(_root.FullName, "Mine");
        var link = Path.Combine(_root.FullName, "AllUsersLike");

        try
        {
            Directory.CreateSymbolicLink(link, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return; // creating links needs privileges this machine may not grant
        }

        var entries = await Scan(ScanOptions.Everything);

        Assert.DoesNotContain(entries, e => e.FullPath.Contains("AllUsersLike"));
        Assert.Equal(23, entries.Count); // exactly as if the link were not there
    }

    [Fact]
    public async Task TheSampleBudgetIsNotSpentOnFilesThatWouldBeThrownAway()
    {
        // Filtering inside the walk keeps excluded files from eating the cap.
        var paths = ProtectedLikeAMachine();

        var entries = await Scan(new ScanOptions(
            MaxFiles: 15,
            Seed: 1,
            SkipDirectory: path => !paths.AllowsDirectoryContents(path),
            SkipFile: path => !paths.Allows(path)));

        Assert.Equal(15, entries.Count);
        Assert.All(entries, e => Assert.EndsWith(".txt", e.FullPath));
    }
}
