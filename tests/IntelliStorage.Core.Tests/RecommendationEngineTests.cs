using IntelliStorage.Core.Models;
using IntelliStorage.Core.Recommendations;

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
    public void Recommend_Duplicate_SuggestsDelete()
    {
        var engine = new RecommendationEngine();
        var file = MakeFile(ScanCategory.Duplicate);

        var recommendation = engine.Recommend(new[] { file }).Single();

        Assert.Equal(RecommendationAction.Delete, recommendation.Action);
    }

    [Fact]
    public void Recommend_Other_SuggestsKeep()
    {
        var engine = new RecommendationEngine();
        var file = MakeFile(ScanCategory.Other);

        var recommendation = engine.Recommend(new[] { file }).Single();

        Assert.Equal(RecommendationAction.Keep, recommendation.Action);
    }
}
