using IntelliStorage.Core.Models;

namespace IntelliStorage.Core.Learning;

/// <summary>A file drawn for the user to judge, with the information needed to correct for skewed sampling later.</summary>
/// <param name="Stratum">The sampling group the file came from.</param>
/// <param name="SamplingWeight">Share of the stratum in the whole pool divided by its share of the draws.</param>
public sealed record SampledFile(FileFacts Facts, string Stratum, double SamplingWeight);

/// <summary>Groups files by what the rule-based analysis already notices about them.</summary>
public static class Strata
{
    public static IReadOnlyList<string> All { get; } = new[] { "Temp", "LargeStale", "Large", "Stale", "Other" };

    public static string Of(ScanCategory categories)
    {
        if (categories.HasFlag(ScanCategory.Temp))
            return "Temp";

        var large = categories.HasFlag(ScanCategory.LargeFile);
        var stale = categories.HasFlag(ScanCategory.StaleFile);

        if (large && stale)
            return "LargeStale";
        if (large)
            return "Large";
        if (stale)
            return "Stale";

        return "Other";
    }
}

/// <summary>
/// Draws files at random but evenly across strata. A plain random draw would show almost only
/// "Other" files (the vast majority of a real folder) and the network would rarely see a deletable one.
///
/// Sampling depends only on properties that are also network inputs, so the learned P(delete | file)
/// is not biased by it, but the mix of what the user sees is no longer the real mix.
/// Each draw therefore carries a weight (population share / draw share) so that agreement statistics
/// or training can be corrected back to the real distribution.
/// </summary>
public sealed class StratifiedSampler
{
    private readonly Dictionary<string, List<FileFacts>> _remaining = new();
    private readonly Dictionary<string, double> _populationShare = new();
    private readonly Random _random;

    /// <param name="excludedPaths">Files that must not be offered (e.g. already labeled), compared case-insensitively.</param>
    public StratifiedSampler(IEnumerable<FileFacts> files, IReadOnlySet<string>? excludedPaths = null, Random? random = null)
    {
        _random = random ?? new Random();

        foreach (var file in files)
        {
            if (excludedPaths is not null && excludedPaths.Contains(file.Path))
                continue;

            var stratum = Strata.Of(file.Categories);
            if (!_remaining.TryGetValue(stratum, out var list))
                _remaining[stratum] = list = new List<FileFacts>();

            list.Add(file);
        }

        var total = _remaining.Values.Sum(list => list.Count);
        foreach (var (stratum, list) in _remaining)
            _populationShare[stratum] = (double)list.Count / total;
    }

    public int RemainingCount => _remaining.Values.Sum(list => list.Count);

    /// <summary>The next file, or null when everything has been offered.</summary>
    public SampledFile? Next()
    {
        var active = Strata.All.Where(s => _remaining.TryGetValue(s, out var list) && list.Count > 0).ToList();
        if (active.Count == 0)
            return null;

        var stratum = active[_random.Next(active.Count)];
        var pool = _remaining[stratum];

        var index = _random.Next(pool.Count);
        var file = pool[index];
        pool[index] = pool[^1];
        pool.RemoveAt(pool.Count - 1);

        var drawShare = 1.0 / active.Count;
        return new SampledFile(file, stratum, _populationShare[stratum] / drawShare);
    }
}
