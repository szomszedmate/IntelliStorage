using IntelliStorage.Core.Models;

namespace IntelliStorage.Core.Learning;

// A file drawn for labeling, with its stratum and sampling weight.
public sealed record SampledFile(FileFacts Facts, string Stratum, double SamplingWeight);

// Groups files by what the rule-based analysis already notices about them.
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

// Draws files at random but evenly across strata.
public sealed class StratifiedSampler
{
    private readonly Dictionary<string, List<FileFacts>> _remaining = new();
    private readonly Dictionary<string, double> _populationShare = new();
    private readonly Random _random;

    // excludedPaths: Files that must not be offered (e.g. already labeled), compared case-insensitively.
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

    // The next file, or null when everything has been offered.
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
