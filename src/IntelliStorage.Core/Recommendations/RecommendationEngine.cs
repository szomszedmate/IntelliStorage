using IntelliStorage.Core.Models;

namespace IntelliStorage.Core.Recommendations;

public sealed class RecommendationEngine
{
    public IReadOnlyList<Recommendation> Recommend(IEnumerable<AnalyzedFile> files)
    {
        var result = new List<Recommendation>();

        foreach (var file in files)
        {
            result.Add(BuildRecommendation(file));
        }

        return result;
    }

    private static Recommendation BuildRecommendation(AnalyzedFile file)
    {
        var categories = file.Categories;

        // Duplicate: identical content already exists elsewhere — safe to remove regardless of other factors.
        if (categories.HasFlag(ScanCategory.Duplicate))
            return new Recommendation(file, RecommendationAction.Delete, "Duplicate file, identical content already exists elsewhere.");

        // Temp + stale: safe to delete.
        if (categories.HasFlag(ScanCategory.Temp) && categories.HasFlag(ScanCategory.StaleFile))
            return new Recommendation(file, RecommendationAction.Delete, "Temporary file, not accessed in a long time.");

        // Temp only: likely safe to delete, but worth a quick check.
        if (categories.HasFlag(ScanCategory.Temp))
            return new Recommendation(file, RecommendationAction.Review, "Temporary/cache file, review recommended before deletion.");

        // Large and stale: worth archiving.
        if (categories.HasFlag(ScanCategory.LargeFile) && categories.HasFlag(ScanCategory.StaleFile))
            return new Recommendation(file, RecommendationAction.Archive, "Large file, not accessed in a long time — archiving recommended.");

        // Stale only: worth a look.
        if (categories.HasFlag(ScanCategory.StaleFile))
            return new Recommendation(file, RecommendationAction.Review, "This file has not been accessed in a long time.");

        // Large but recently used: keep, just worth noting.
        if (categories.HasFlag(ScanCategory.LargeFile))
            return new Recommendation(file, RecommendationAction.Keep, "Large but actively used file.");

        // Large files, can be downloaded later: safe to delete.
        if (categories.HasFlag(ScanCategory.Downloaded) && categories.HasFlag(ScanCategory.LargeFile))
            return new Recommendation(file, RecommendationAction.Delete, "Large and downloadable file");

        return new Recommendation(file, RecommendationAction.Keep, "No particular reason to take action.");
    }
}
