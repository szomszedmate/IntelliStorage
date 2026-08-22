using IntelliStorage.Core.Analysis;
using IntelliStorage.Core.Models;

namespace IntelliStorage.Core.Tests;

public class AnalysisEngineTests
{
    private static FileEntry MakeEntry(string path, long sizeBytes, int daysSinceLastAccess)
    {
        var lastAccess = DateTime.UtcNow.AddDays(-daysSinceLastAccess);
        return new FileEntry(path, sizeBytes, lastAccess, lastAccess, Path.GetExtension(path));
    }

    [Fact]
    public void Analyze_FlagsTempPathAsTemp()
    {
        var entry = MakeEntry(@"C:\Users\test\AppData\Local\Temp\file.tmp", 100, 1);
        var engine = new AnalysisEngine();

        var result = engine.Analyze(new[] { entry });

        Assert.True(result[0].Categories.HasFlag(ScanCategory.Temp));
    }

    [Fact]
    public void Analyze_FlagsLargeFileAboveThreshold()
    {
        var options = new AnalysisOptions { LargeFileThresholdBytes = 1000 };
        var entry = MakeEntry(@"C:\data\big.bin", 2000, 1);
        var engine = new AnalysisEngine(options);

        var result = engine.Analyze(new[] { entry });

        Assert.True(result[0].Categories.HasFlag(ScanCategory.LargeFile));
    }

    [Fact]
    public void Analyze_FlagsStaleFileBeyondThreshold()
    {
        var options = new AnalysisOptions { StaleFileThresholdDays = 30 };
        var entry = MakeEntry(@"C:\data\old.txt", 100, 60);
        var engine = new AnalysisEngine(options);

        var result = engine.Analyze(new[] { entry });

        Assert.True(result[0].Categories.HasFlag(ScanCategory.StaleFile));
    }

    [Fact]
    public void Analyze_RecentSmallNonTempFile_IsCategorizedAsOther()
    {
        var entry = MakeEntry(@"C:\data\recent.txt", 100, 1);
        var engine = new AnalysisEngine();

        var result = engine.Analyze(new[] { entry });

        Assert.Equal(ScanCategory.Other, result[0].Categories);
    }

    [Fact]
    public void Analyze_FlagsFileListedInADuplicateGroup()
    {
        var entryA = MakeEntry(@"C:\data\a.txt", 100, 1);
        var entryB = MakeEntry(@"C:\data\b.txt", 100, 1);
        var duplicateGroups = new[] { new DuplicateGroup("hash", new[] { entryA, entryB }) };
        var engine = new AnalysisEngine();

        var result = engine.Analyze(new[] { entryA, entryB }, duplicateGroups);

        Assert.All(result, r => Assert.True(r.Categories.HasFlag(ScanCategory.Duplicate)));
    }

    [Fact]
    public void Analyze_WithoutDuplicateGroups_DoesNotFlagDuplicate()
    {
        var entry = MakeEntry(@"C:\data\a.txt", 100, 1);
        var engine = new AnalysisEngine();

        var result = engine.Analyze(new[] { entry });

        Assert.False(result[0].Categories.HasFlag(ScanCategory.Duplicate));
    }
}
