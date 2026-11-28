using IntelliStorage.Core.Models;
using IntelliStorage.Core.Recommendations;
using IntelliStorage.Core.Safety;

namespace IntelliStorage.Core.Tests;

public class RecommendationEngineTests
{
    private static AnalyzedFile MakeFile(ScanCategory categories)
    {
        var entry = new FileEntry(@"C:\data\file.dat", 100, DateTime.UtcNow, DateTime.UtcNow, ".dat");
        return new AnalyzedFile(entry, categories);
    }

    [Fact]
    public void Recommend_TempAndStale_SuggestsDelete()
    {
        var engine = new RecommendationEngine();
        var file = MakeFile(ScanCategory.Temp | ScanCategory.StaleFile);

        var recommendation = engine.Recommend(new[] { file }).Single();

        Assert.Equal(RecommendationAction.Delete, recommendation.Action);
    }

    [Fact]
    public void Recommend_LargeAndStale_SuggestsArchive()
    {
        var engine = new RecommendationEngine();
        var file = MakeFile(ScanCategory.LargeFile | ScanCategory.StaleFile);

        var recommendation = engine.Recommend(new[] { file }).Single();

        Assert.Equal(RecommendationAction.Archive, recommendation.Action);
    }

    [Fact]
    public void Recommend_Other_SuggestsKeep()
    {
        var engine = new RecommendationEngine();
        var file = MakeFile(ScanCategory.Other);

        var recommendation = engine.Recommend(new[] { file }).Single();

        Assert.Equal(RecommendationAction.Keep, recommendation.Action);
    }

    // ----- files that came from the web -----

    private static AnalyzedFile Downloaded(ScanCategory categories, string path = @"C:\Users\Someone\Downloads\big.iso")
    {
        var entry = new FileEntry(
            path, 4L * 1024 * 1024 * 1024, DateTime.UtcNow, DateTime.UtcNow, ".iso",
            DownloadSourceUrl: "https://example.invalid/big.iso");

        return new AnalyzedFile(entry, categories);
    }

    [Fact]
    public void ALargeStaleDownloadIsRecommendedForDeletion()
    {
        // This rule used to be unreachable: the large-file branches above it returned first, so a file that
        // could simply be downloaded again was recommended for archiving instead.
        var file = Downloaded(ScanCategory.Downloaded | ScanCategory.LargeFile | ScanCategory.StaleFile);

        var recommendation = new RecommendationEngine().Recommend(new[] { file }).Single();

        Assert.Equal(RecommendationAction.Delete, recommendation.Action);
    }

    [Fact]
    public void ALargeDownloadInActiveUseIsOnlyPutUpForReview()
    {
        // Downloadable again is not a reason to take a file away from someone who is using it.
        var file = Downloaded(ScanCategory.Downloaded | ScanCategory.LargeFile);

        var recommendation = new RecommendationEngine().Recommend(new[] { file }).Single();

        Assert.Equal(RecommendationAction.Review, recommendation.Action);
    }

    // ----- duplicates -----

    private static readonly DateTime Original = new(2024, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private static FileEntry Copy(string path, DateTime? writtenUtc = null, string? downloadedFrom = null) =>
        new(path, 2048, Original, writtenUtc ?? Original, Path.GetExtension(path), downloadedFrom);

    private static IReadOnlyList<Recommendation> RecommendDuplicates(
        IReadOnlyList<FileEntry> copies,
        ProtectedPaths? protectedPaths = null)
    {
        var analyzed = copies.Select(c => new AnalyzedFile(c, ScanCategory.Duplicate)).ToList();
        var groups = new[] { new DuplicateGroup("HASH", copies) };

        return new RecommendationEngine().Recommend(analyzed, groups, protectedPaths);
    }

    [Fact]
    public void OneCopyOfADuplicateIsAlwaysKept()
    {
        // Recommending every copy for deletion and leaving the user to untick one is how identical content
        // becomes no content.
        var result = RecommendDuplicates(new[]
        {
            Copy(@"D:\Photos\holiday.jpg"),
            Copy(@"D:\Backup\holiday.jpg", Original.AddDays(5)),
            Copy(@"D:\Backup\copy2\holiday.jpg", Original.AddDays(6)),
        });

        Assert.Single(result.Where(r => r.Action == RecommendationAction.Keep));
        Assert.Equal(2, result.Count(r => r.Action == RecommendationAction.Delete));
    }

    [Fact]
    public void TheOldestCopyIsTheOneKept()
    {
        var result = RecommendDuplicates(new[]
        {
            Copy(@"D:\Backup\holiday.jpg", Original.AddDays(5)),
            Copy(@"D:\Photos\holiday.jpg", Original),
        });

        var kept = result.Single(r => r.Action == RecommendationAction.Keep);
        Assert.Equal(@"D:\Photos\holiday.jpg", kept.File.Entry.FullPath);
    }

    [Fact]
    public void ACopyThatCameFromTheWebIsTheOneGivenUp()
    {
        var result = RecommendDuplicates(new[]
        {
            Copy(@"D:\Downloads\setup.zip", Original, downloadedFrom: "https://example.invalid/setup.zip"),
            Copy(@"D:\Archive\setup.zip", Original.AddDays(10)),
        });

        var kept = result.Single(r => r.Action == RecommendationAction.Keep);
        Assert.Equal(@"D:\Archive\setup.zip", kept.File.Entry.FullPath);
    }

    [Fact]
    public void ADuplicateSharedWithAnInstalledProgramIsNotDeletedAtAll()
    {
        // The same runtime DLL shipped by two programs is genuinely byte-identical and genuinely needed
        // twice, so "a copy exists elsewhere" says nothing about whether this one can go.
        var protectedPaths = new ProtectedPaths(new[]
        {
            new ProtectedRoot(@"C:\Program Files", "an installed program's folder"),
        });

        var result = RecommendDuplicates(
            new[]
            {
                Copy(@"C:\Program Files\Vendor\runtime.dll"),
                Copy(@"D:\PortableApp\runtime.dll", Original.AddDays(1)),
            },
            protectedPaths);

        Assert.All(result, r => Assert.Equal(RecommendationAction.Review, r.Action));
        Assert.Contains("protected location", result[0].Reason);
    }

    [Fact]
    public void ADuplicateWithoutItsGroupIsOnlyPutUpForReview()
    {
        // The flag alone cannot say which copy this is, so the honest answer is to make the user look.
        var file = MakeFile(ScanCategory.Duplicate);

        var recommendation = new RecommendationEngine().Recommend(new[] { file }).Single();

        Assert.Equal(RecommendationAction.Review, recommendation.Action);
    }

    [Fact]
    public void AGroupOfOneIsNotTreatedAsADuplicateAtAll()
    {
        var result = RecommendDuplicates(new[] { Copy(@"D:\Photos\holiday.jpg") });

        Assert.Equal(RecommendationAction.Review, result.Single().Action);
    }
}
