using IntelliStorage.Core.Models;
using IntelliStorage.Core.Safety;

namespace IntelliStorage.Core.Recommendations;

public sealed class RecommendationEngine
{
    // Builds the recommendations; pass the duplicate groups so one copy is kept.
    public IReadOnlyList<Recommendation> Recommend(
        IEnumerable<AnalyzedFile> files,
        IReadOnlyList<DuplicateGroup>? duplicateGroups = null,
        ProtectedPaths? protectedPaths = null)
    {
        var duplicatePlan = PlanDuplicates(duplicateGroups, protectedPaths);
        var result = new List<Recommendation>();

        foreach (var file in files)
        {
            result.Add(BuildRecommendation(file, duplicatePlan));
        }

        return result;
    }

    private sealed record DuplicateVerdict(RecommendationAction Action, string Reason);

    // Decides each duplicate group as a whole: keep one copy, or review all if one is protected.
    private static Dictionary<string, DuplicateVerdict> PlanDuplicates(
        IReadOnlyList<DuplicateGroup>? duplicateGroups,
        ProtectedPaths? protectedPaths)
    {
        var plan = new Dictionary<string, DuplicateVerdict>(StringComparer.OrdinalIgnoreCase);

        if (duplicateGroups is null)
            return plan;

        foreach (var group in duplicateGroups)
        {
            if (group.Files.Count < 2)
                continue; // a group of one is not a duplicate, whatever the hashing produced

            var programCopy = protectedPaths is not null
                ? group.Files.FirstOrDefault(f => !protectedPaths.Allows(f.FullPath))
                : null;

            if (programCopy is not null)
            {
                var reason = "Identical copies exist, but one of them is in a protected location " +
                             $"({protectedPaths!.ReasonFor(programCopy.FullPath)}) — the copies are probably not interchangeable.";

                foreach (var file in group.Files)
                    plan[file.FullPath] = new DuplicateVerdict(RecommendationAction.Review, reason);

                continue;
            }

            var keeper = ChooseKeeper(group.Files);
            var others = group.Files.Count - 1;

            plan[keeper.FullPath] = new DuplicateVerdict(
                RecommendationAction.Keep,
                $"The copy to keep. {others} identical cop{(others == 1 ? "y" : "ies")} elsewhere, recommended for deletion.");

            foreach (var file in group.Files)
            {
                if (string.Equals(file.FullPath, keeper.FullPath, StringComparison.OrdinalIgnoreCase))
                    continue;

                plan[file.FullPath] = new DuplicateVerdict(
                    RecommendationAction.Delete,
                    $"Duplicate file. The copy kept is {keeper.FullPath}.");
            }
        }

        return plan;
    }

    // Picks the copy to keep: not downloaded, then oldest, then shortest path.
    private static FileEntry ChooseKeeper(IReadOnlyList<FileEntry> files) => files
        .OrderBy(f => f.DownloadSourceUrl is null ? 0 : 1)
        .ThenBy(f => f.LastWriteTimeUtc)
        .ThenBy(f => f.FullPath.Length)
        .ThenBy(f => f.FullPath, StringComparer.OrdinalIgnoreCase)
        .First();

    private static Recommendation BuildRecommendation(
        AnalyzedFile file,
        Dictionary<string, DuplicateVerdict> duplicatePlan)
    {
        var categories = file.Categories;

        // Duplicate: decided for the group as a whole, see PlanDuplicates.
        if (duplicatePlan.TryGetValue(file.Entry.FullPath, out var verdict))
            return new Recommendation(file, verdict.Action, verdict.Reason);

        // A duplicate without its group can only be reviewed.
        if (categories.HasFlag(ScanCategory.Duplicate))
            return new Recommendation(file, RecommendationAction.Review, "Duplicate file, identical content already exists elsewhere.");

        // Temp + stale: safe to delete.
        if (categories.HasFlag(ScanCategory.Temp) && categories.HasFlag(ScanCategory.StaleFile))
            return new Recommendation(file, RecommendationAction.Delete, "Temporary file, not accessed in a long time.");

        // Temp only: likely safe to delete, but worth a quick check.
        if (categories.HasFlag(ScanCategory.Temp))
            return new Recommendation(file, RecommendationAction.Review, "Temporary/cache file, review recommended before deletion.");

        // Large, downloaded and stale: it can be downloaded again, so delete.
        if (categories.HasFlag(ScanCategory.Downloaded) &&
            categories.HasFlag(ScanCategory.LargeFile) &&
            categories.HasFlag(ScanCategory.StaleFile))
        {
            return new Recommendation(file, RecommendationAction.Delete, "Large file from the web, not opened in a long time — it can be downloaded again.");
        }

        // Large and downloaded but recently used: review.
        if (categories.HasFlag(ScanCategory.Downloaded) && categories.HasFlag(ScanCategory.LargeFile))
            return new Recommendation(file, RecommendationAction.Review, "Large file from the web — downloadable again, but recently used.");

        // Large and stale: worth archiving.
        if (categories.HasFlag(ScanCategory.LargeFile) && categories.HasFlag(ScanCategory.StaleFile))
            return new Recommendation(file, RecommendationAction.Archive, "Large file, not accessed in a long time — archiving recommended.");

        // Stale only: worth a look.
        if (categories.HasFlag(ScanCategory.StaleFile))
            return new Recommendation(file, RecommendationAction.Review, "This file has not been accessed in a long time.");

        // Large but recently used: keep, just worth noting.
        if (categories.HasFlag(ScanCategory.LargeFile))
            return new Recommendation(file, RecommendationAction.Keep, "Large but actively used file.");

        return new Recommendation(file, RecommendationAction.Keep, "No particular reason to take action.");
    }
}
