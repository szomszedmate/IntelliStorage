using IntelliStorage.Core.Models;

namespace IntelliStorage.Core.Analysis;

public sealed class AnalysisEngine
{
    private readonly AnalysisOptions _options;

    public AnalysisEngine(AnalysisOptions? options = null)
    {
        _options = options ?? new AnalysisOptions();
    }

    public IReadOnlyList<AnalyzedFile> Analyze(
        IEnumerable<FileEntry> entries,
        IReadOnlyList<DuplicateGroup>? duplicateGroups = null)
    {
        var now = DateTime.UtcNow;
        var result = new List<AnalyzedFile>();
        var duplicatePaths = BuildDuplicatePathSet(duplicateGroups);

        foreach (var entry in entries)
        {
            var categories = ScanCategory.None;

            if (IsKnownTempPath(entry.FullPath))
                categories |= ScanCategory.Temp;

            if (entry.SizeBytes >= _options.LargeFileThresholdBytes)
                categories |= ScanCategory.LargeFile;

            if ((now - entry.LastAccessTimeUtc).TotalDays >= _options.StaleFileThresholdDays)
                categories |= ScanCategory.StaleFile;

            if (duplicatePaths.Contains(entry.FullPath))
                categories |= ScanCategory.Duplicate;

            if (entry.DownloadSourceUrl is not null)
                categories |= ScanCategory.Downloaded;

            if (categories == ScanCategory.None)
                categories = ScanCategory.Other;

            result.Add(new AnalyzedFile(entry, categories));
        }

        return result;
    }

    private static HashSet<string> BuildDuplicatePathSet(IReadOnlyList<DuplicateGroup>? duplicateGroups)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (duplicateGroups is null)
            return paths;

        foreach (var group in duplicateGroups)
        foreach (var file in group.Files)
            paths.Add(file.FullPath);

        return paths;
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
