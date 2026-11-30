using IntelliStorage.Core.Analysis;
using IntelliStorage.Core.Models;
using IntelliStorage.Core.Recommendations;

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
    public void Analyze_FlagsFileWithDownloadSourceAsDownloaded()
    {
        var entry = MakeEntry(@"C:\data\setup.zip", 100, 1) with { DownloadSourceUrl = "https://example.com/setup.zip" };
        var engine = new AnalysisEngine();

        var result = engine.Analyze(new[] { entry });

        Assert.Equal(ScanCategory.Downloaded, result[0].Categories);
    }

    // Goes through both engines: the rule was once tested with a hand-set flag that the analysis never produced.
    [Fact]
    public void Analyze_LargeStaleDownload_IsRecommendedForDeletion()
    {
        var options = new AnalysisOptions { LargeFileThresholdBytes = 1000, StaleFileThresholdDays = 30 };
        var entry = MakeEntry(@"C:\data\image.iso", 2000, 60) with { DownloadSourceUrl = "https://example.com/image.iso" };

        var analyzed = new AnalysisEngine(options).Analyze(new[] { entry });
        var recommendations = new RecommendationEngine().Recommend(analyzed);

        Assert.Equal(RecommendationAction.Delete, recommendations[0].Action);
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
