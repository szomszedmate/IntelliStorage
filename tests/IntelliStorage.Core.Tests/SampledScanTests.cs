using IntelliStorage.Core.Models;
using IntelliStorage.Core.Scanning;

namespace IntelliStorage.Core.Tests;

public class SampledScanTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("intellistorage-sampled-scan-");

    /// <summary>Ten folders of twenty files each, so a sample can be told apart from a prefix of the walk.</summary>
    public SampledScanTests()
    {
        for (var folder = 0; folder < 10; folder++)
        {
            var directory = Directory.CreateDirectory(Path.Combine(_root.FullName, $"folder{folder}"));

            for (var file = 0; file < 20; file++)
                File.WriteAllText(Path.Combine(directory.FullName, $"file{file}.txt"), "x");
        }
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

    private Task<IReadOnlyList<FileEntry>> Scan(ScanOptions? options) =>
        new FileSystemScanner().ScanAsync(_root.FullName, progress: null, cancellationToken: default, options);

    [Fact]
    public async Task TheScanStopsAtTheLimit()
    {
        var entries = await Scan(new ScanOptions(MaxFiles: 50, Seed: 1));

        Assert.Equal(50, entries.Count);
    }

    [Fact]
    public async Task ALimitLargerThanTheTreeReturnsEverything()
    {
        var entries = await Scan(new ScanOptions(MaxFiles: 10_000, Seed: 1));

        Assert.Equal(200, entries.Count);
    }

    [Fact]
    public async Task NoLimitStillReturnsEverything()
    {
        // The analysis tab depends on this: there you do want the whole tree.
        Assert.Equal(200, (await Scan(null)).Count);
        Assert.Equal(200, (await Scan(ScanOptions.Everything)).Count);
    }

    [Fact]
    public async Task TheSampleIsSpreadAcrossTheTreeRatherThanTakenFromOneCorner()
    {
        // This is the whole point. A depth-first walk cut short returns the first 30 files of one folder,
        // which would teach the network about one corner of the disk and nothing else.
        var entries = await Scan(new ScanOptions(MaxFiles: 30, Seed: 1));

        var folders = entries
            .Select(e => Path.GetFileName(Path.GetDirectoryName(e.FullPath))!)
            .Distinct()
            .Count();

        Assert.Equal(30, entries.Count);
        Assert.True(folders >= 2, $"all {entries.Count} files came from {folders} folder(s)");
    }

    [Fact]
    public async Task TheSameSeedSeesTheSameFiles()
    {
        // Reproducibility is what makes a sampled measurement re-derivable.
        var first = await Scan(new ScanOptions(MaxFiles: 40, Seed: 7));
        var again = await Scan(new ScanOptions(MaxFiles: 40, Seed: 7));

        Assert.Equal(first.Select(e => e.FullPath), again.Select(e => e.FullPath));
    }

    [Fact]
    public async Task ADifferentSeedSeesDifferentFiles()
    {
        var first = await Scan(new ScanOptions(MaxFiles: 40, Seed: 7));
        var other = await Scan(new ScanOptions(MaxFiles: 40, Seed: 8));

        Assert.NotEqual(first.Select(e => e.FullPath), other.Select(e => e.FullPath));
    }

    [Fact]
    public async Task EveryFileIsReturnedOnlyOnce()
    {
        var entries = await Scan(new ScanOptions(MaxFiles: 120, Seed: 3));

        Assert.Equal(120, entries.Select(e => e.FullPath).Distinct().Count());
    }

    [Fact]
    public async Task ASampledScanCanBeCancelled()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new FileSystemScanner().ScanAsync(
            _root.FullName,
            progress: null,
            cancellation.Token,
            new ScanOptions(MaxFiles: 50)));
    }

    [Fact]
    public async Task ProgressIsReportedAndEndsWithWhatWasActuallyCollected()
    {
        var reports = new List<ScanProgress>();
        var progress = new Progress<ScanProgress>(reports.Add);

        var entries = await new FileSystemScanner().ScanAsync(
            _root.FullName, progress, default, new ScanOptions(MaxFiles: 50, Seed: 2));

        // Progress is reported on a background thread, so give the posted callbacks a moment to land.
        for (var i = 0; i < 50 && reports.Count == 0; i++)
            await Task.Delay(10);

        Assert.Equal(50, entries.Count);
        Assert.NotEmpty(reports);
        Assert.Equal(50, reports[^1].FilesScanned);
    }
}
