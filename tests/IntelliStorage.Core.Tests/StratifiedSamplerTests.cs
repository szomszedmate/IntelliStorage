using IntelliStorage.Core.Learning;
using IntelliStorage.Core.Models;

namespace IntelliStorage.Core.Tests;

public class StratifiedSamplerTests
{
    private static readonly DateTime Now = new(2026, 10, 19, 12, 0, 0, DateTimeKind.Utc);

    private static FileFacts File(string path, ScanCategory categories = ScanCategory.Other) =>
        new(path, 1000, Now, Now, ".txt", categories, false);

    private static List<FileFacts> Files(int count, string prefix, ScanCategory categories) =>
        Enumerable.Range(0, count).Select(i => File($@"C:\{prefix}\{i}.txt", categories)).ToList();

    private static List<SampledFile> DrawAll(StratifiedSampler sampler)
    {
        var drawn = new List<SampledFile>();
        while (sampler.Next() is { } next)
            drawn.Add(next);
        return drawn;
    }

    [Theory]
    [InlineData(ScanCategory.Other, "Other")]
    [InlineData(ScanCategory.Temp, "Temp")]
    [InlineData(ScanCategory.Temp | ScanCategory.StaleFile | ScanCategory.LargeFile, "Temp")]
    [InlineData(ScanCategory.LargeFile | ScanCategory.StaleFile, "LargeStale")]
    [InlineData(ScanCategory.LargeFile, "Large")]
    [InlineData(ScanCategory.StaleFile, "Stale")]
    [InlineData(ScanCategory.StaleFile | ScanCategory.Duplicate, "Stale")]
    public void Strata_Of_MapsCategoriesToASingleStratum(ScanCategory categories, string expected)
    {
        Assert.Equal(expected, Strata.Of(categories));
    }

    [Fact]
    public void Next_OffersEveryFileExactlyOnce_ThenReturnsNull()
    {
        var files = Files(30, "a", ScanCategory.Other)
            .Concat(Files(5, "t", ScanCategory.Temp))
            .Concat(Files(3, "s", ScanCategory.StaleFile))
            .ToList();
        var sampler = new StratifiedSampler(files, random: new Random(1));

        var drawn = DrawAll(sampler);

        Assert.Equal(files.Count, drawn.Count);
        Assert.Equal(files.Select(f => f.Path).OrderBy(p => p), drawn.Select(d => d.Facts.Path).OrderBy(p => p));
        Assert.Null(sampler.Next());
        Assert.Equal(0, sampler.RemainingCount);
    }

    [Fact]
    public void Next_ReturnsNullForAnEmptyPool()
    {
        Assert.Null(new StratifiedSampler(Array.Empty<FileFacts>()).Next());
    }

    [Fact]
    public void Constructor_SkipsExcludedPathsCaseInsensitively()
    {
        var files = new[] { File(@"C:\a\one.txt"), File(@"C:\a\two.txt"), File(@"C:\a\three.txt") };
        var excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"c:\A\ONE.txt" };

        var drawn = DrawAll(new StratifiedSampler(files, excluded, new Random(1)));

        Assert.Equal(2, drawn.Count);
        Assert.DoesNotContain(drawn, d => d.Facts.Path == @"C:\a\one.txt");
    }

    [Fact]
    public void Next_ShowsRareStrataFarMoreOftenThanTheirNaturalShare()
    {
        // 5% of the pool is Temp. A plain random draw would show ~0-1 of them in the first 10 files.
        var files = Files(95, "other", ScanCategory.Other).Concat(Files(5, "temp", ScanCategory.Temp)).ToList();
        var sampler = new StratifiedSampler(files, random: new Random(42));

        var firstTen = Enumerable.Range(0, 10).Select(_ => sampler.Next()!).ToList();

        Assert.True(firstTen.Count(d => d.Stratum == "Temp") >= 3);
    }

    [Fact]
    public void Next_WeightsCorrectBackToTheNaturalDistribution()
    {
        var files = Files(90, "other", ScanCategory.Other).Concat(Files(10, "temp", ScanCategory.Temp)).ToList();
        var sampler = new StratifiedSampler(files, random: new Random(7));

        var first = sampler.Next()!;

        // Two strata, so each is drawn half of the time: weight = natural share / 0.5.
        var expected = first.Stratum == "Temp" ? 0.10 / 0.5 : 0.90 / 0.5;
        Assert.Equal(expected, first.SamplingWeight, precision: 10);
    }

    [Fact]
    public void Next_AdaptsTheWeightWhenAStratumRunsOut()
    {
        var files = Files(9, "other", ScanCategory.Other).Concat(Files(1, "temp", ScanCategory.Temp)).ToList();
        var sampler = new StratifiedSampler(files, random: new Random(3));

        var drawn = DrawAll(sampler);

        // After the only Temp file is gone, "Other" is drawn alone (draw share 1.0).
        var lastOther = drawn.Last();
        Assert.Equal("Other", lastOther.Stratum);
        Assert.Equal(0.9 / 1.0, lastOther.SamplingWeight, precision: 10);
    }

    [Fact]
    public void Next_IsReproducibleForTheSameSeed()
    {
        var files = Files(20, "a", ScanCategory.Other).Concat(Files(5, "t", ScanCategory.Temp)).ToList();

        var first = DrawAll(new StratifiedSampler(files, random: new Random(99))).Select(d => d.Facts.Path);
        var second = DrawAll(new StratifiedSampler(files, random: new Random(99))).Select(d => d.Facts.Path);

        Assert.Equal(first, second);
    }
}
