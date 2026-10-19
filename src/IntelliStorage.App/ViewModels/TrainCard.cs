using IntelliStorage.Core.Formatting;
using IntelliStorage.Core.Learning;

namespace IntelliStorage.App.ViewModels;

/// <summary>
/// What the user sees about a file while deciding. Deliberately shows no rule-based verdict
/// (Temp/Stale/...): the network should learn the user's own habits, not echo the heuristic.
/// </summary>
public sealed record TrainCard(
    string Path,
    string Size,
    string LastAccessed,
    string LastModified,
    string FileType,
    string Downloaded)
{
    public static TrainCard From(FileFacts facts)
    {
        var group = FeatureExtractor.GroupOf(facts.Extension);
        var extension = string.IsNullOrWhiteSpace(facts.Extension) ? "no extension" : facts.Extension;

        return new TrainCard(
            facts.Path,
            ByteSizeFormatter.Format(facts.SizeBytes),
            facts.LastAccessTimeUtc.ToLocalTime().ToString("yyyy.MM.dd"),
            facts.LastWriteTimeUtc.ToLocalTime().ToString("yyyy.MM.dd"),
            $"{group} ({extension})",
            facts.HasDownloadSource ? "Yes, downloaded from the internet" : "No / unknown");
    }
}
