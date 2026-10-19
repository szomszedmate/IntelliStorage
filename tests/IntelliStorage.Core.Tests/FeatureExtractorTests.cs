using IntelliStorage.Core.Learning;
using IntelliStorage.Core.Models;

namespace IntelliStorage.Core.Tests;

public class FeatureExtractorTests
{
    private static readonly DateTime Now = new(2026, 10, 19, 12, 0, 0, DateTimeKind.Utc);

    private static FileFacts Facts(
        string path = @"C:\data\file.txt",
        long size = 1000,
        int daysSinceAccess = 10,
        int daysSinceWrite = 20,
        string extension = ".txt",
        ScanCategory categories = ScanCategory.Other,
        bool hasDownloadSource = false) =>
        new(path, size, Now.AddDays(-daysSinceAccess), Now.AddDays(-daysSinceWrite), extension, categories, hasDownloadSource);

    private static float Feature(float[] vector, string name) => vector[FeatureExtractor.FeatureNames.ToList().IndexOf(name)];

    [Fact]
    public void Extract_ReturnsOneValuePerFeatureName()
    {
        var vector = FeatureExtractor.Extract(Facts(), Now);

        Assert.Equal(FeatureExtractor.FeatureNames.Count, vector.Length);
        Assert.Equal(FeatureExtractor.FeatureCount, vector.Length);
    }

    [Fact]
    public void Extract_KeepsEveryValueBetweenZeroAndOne_EvenForExtremeInput()
    {
        var extreme = Facts(
            path: @"C:\a\b\c\d\e\f\g\h\i\j\k\l\m\n\o\p\file.exe",
            size: long.MaxValue,
            daysSinceAccess: 100_000,
            daysSinceWrite: -50,
            extension: ".exe",
            categories: ScanCategory.Temp | ScanCategory.LargeFile | ScanCategory.StaleFile,
            hasDownloadSource: true);

        var vector = FeatureExtractor.Extract(extreme, Now);

        Assert.All(vector, value => Assert.InRange(value, 0f, 1f));
    }

    [Fact]
    public void Extract_SetsCategoryFlags()
    {
        var vector = FeatureExtractor.Extract(Facts(categories: ScanCategory.Temp | ScanCategory.StaleFile), Now);

        Assert.Equal(1f, Feature(vector, "flag_temp"));
        Assert.Equal(0f, Feature(vector, "flag_large"));
        Assert.Equal(1f, Feature(vector, "flag_stale"));
    }

    [Fact]
    public void Extract_IgnoresTheDuplicateFlagInThisVersion()
    {
        var plain = FeatureExtractor.Extract(Facts(categories: ScanCategory.StaleFile), Now);
        var withDuplicate = FeatureExtractor.Extract(Facts(categories: ScanCategory.StaleFile | ScanCategory.Duplicate), Now);

        Assert.Equal(plain, withDuplicate);
    }

    [Theory]
    [InlineData(".pdf", FileTypeGroup.Document)]
    [InlineData(".JPG", FileTypeGroup.Image)]
    [InlineData("mp4", FileTypeGroup.Media)]
    [InlineData(".zip", FileTypeGroup.Archive)]
    [InlineData(".exe", FileTypeGroup.Executable)]
    [InlineData(".tmp", FileTypeGroup.TempLike)]
    [InlineData(".qwerty", FileTypeGroup.Other)]
    [InlineData("", FileTypeGroup.Other)]
    public void GroupOf_MapsExtensionsCaseInsensitively(string extension, FileTypeGroup expected)
    {
        Assert.Equal(expected, FeatureExtractor.GroupOf(extension));
    }

    [Fact]
    public void Extract_SetsExactlyOneFileTypeFeature()
    {
        var vector = FeatureExtractor.Extract(Facts(extension: ".png"), Now);

        var typeFeatures = FeatureExtractor.FeatureNames
            .Select((name, index) => (name, value: vector[index]))
            .Where(f => f.name.StartsWith("type_"))
            .ToList();

        Assert.Equal(1f, typeFeatures.Sum(f => f.value));
        Assert.Equal(1f, Feature(vector, "type_image"));
    }

    [Fact]
    public void Extract_MeasuresDaysRelativeToTheReferenceTime()
    {
        var facts = Facts(daysSinceAccess: 73);

        var atNow = Feature(FeatureExtractor.Extract(facts, Now), "days_since_access");
        var tenDaysLater = Feature(FeatureExtractor.Extract(facts, Now.AddDays(10)), "days_since_access");

        Assert.Equal(73f / 730f, atNow, precision: 4);
        Assert.Equal(83f / 730f, tenDaysLater, precision: 4);
    }

    [Fact]
    public void Extract_ScalesSizeLogarithmically()
    {
        var small = Feature(FeatureExtractor.Extract(Facts(size: 1_000), Now), "log_size");
        var large = Feature(FeatureExtractor.Extract(Facts(size: 1_000_000_000), Now), "log_size");

        Assert.True(large > small);
        Assert.InRange(large, 0.7f, 0.8f);
    }

    [Fact]
    public void Extract_MarksFilesWithADownloadSource()
    {
        Assert.Equal(1f, Feature(FeatureExtractor.Extract(Facts(hasDownloadSource: true), Now), "has_download_source"));
        Assert.Equal(0f, Feature(FeatureExtractor.Extract(Facts(hasDownloadSource: false), Now), "has_download_source"));
    }

    [Fact]
    public void FileFacts_From_CopiesTheRelevantFieldsFromAnAnalyzedFile()
    {
        var entry = new FileEntry(@"C:\x\y.zip", 123, Now, Now, ".zip", "https://example.com/y.zip");
        var analyzed = new AnalyzedFile(entry, ScanCategory.StaleFile);

        var facts = FileFacts.From(analyzed);

        Assert.Equal(@"C:\x\y.zip", facts.Path);
        Assert.Equal(123, facts.SizeBytes);
        Assert.Equal(ScanCategory.StaleFile, facts.Categories);
        Assert.True(facts.HasDownloadSource);
    }
}
