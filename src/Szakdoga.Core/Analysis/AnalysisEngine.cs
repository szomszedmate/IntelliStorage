using Szakdoga.Core.Models;

namespace Szakdoga.Core.Analysis;

public sealed class AnalysisEngine
{
    private readonly AnalysisOptions _options;

    public AnalysisEngine(AnalysisOptions? options = null)
    {
        _options = options ?? new AnalysisOptions();
    }

    public IReadOnlyList<AnalyzedFile> Analyze(IEnumerable<FileEntry> entries)
    {
        var now = DateTime.UtcNow;
        var result = new List<AnalyzedFile>();

        foreach (var entry in entries)
        {
            var categories = ScanCategory.None;

            if (IsKnownTempPath(entry.FullPath))
                categories |= ScanCategory.Temp;

            if (entry.SizeBytes >= _options.LargeFileThresholdBytes)
                categories |= ScanCategory.LargeFile;

            if ((now - entry.LastAccessTimeUtc).TotalDays >= _options.StaleFileThresholdDays)
                categories |= ScanCategory.StaleFile;

            if (categories == ScanCategory.None)
                categories = ScanCategory.Other;

            result.Add(new AnalyzedFile(entry, categories));
        }

        return result;
    }

    private bool IsKnownTempPath(string fullPath)
    {
        foreach (var fragment in _options.KnownTempPathFragments)
        {
            if (fullPath.Contains(fragment, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
