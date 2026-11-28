using System.Text.Json;

namespace IntelliStorage.Core.Analysis;

/// <summary>
/// Reads and writes <see cref="AnalysisOptions"/> as a small JSON file.
///
/// The thresholds are judgement calls, not findings: 500 MB and 180 days are reasonable defaults and
/// nothing more. Keeping them editable, and saying so, is the honest way to present a rule-based engine —
/// a user whose disk or habits differ can move them instead of being told what counts as large.
/// </summary>
public sealed class AnalysisOptionsStore(string filePath)
{
    public string FilePath { get; } = filePath;

    /// <summary>What was saved, or the defaults when the file is missing, unreadable or nonsensical.</summary>
    public AnalysisOptions Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var saved = JsonSerializer.Deserialize<AnalysisOptions>(File.ReadAllText(FilePath));
                if (saved is not null)
                    return Sanitize(saved);
            }
        }
        catch (JsonException)
        {
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        return new AnalysisOptions();
    }

    public void Save(AnalysisOptions options)
    {
        var directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        File.WriteAllText(FilePath, JsonSerializer.Serialize(Sanitize(options)));
    }

    /// <summary>
    /// Keeps a hand-edited or half-written file from producing rules that flag everything. A zero-byte
    /// threshold would make every file large; a zero-day one would make every file stale.
    /// </summary>
    private static AnalysisOptions Sanitize(AnalysisOptions options) => new()
    {
        LargeFileThresholdBytes = Math.Max(1, options.LargeFileThresholdBytes),
        StaleFileThresholdDays = Math.Max(1, options.StaleFileThresholdDays),
        KnownTempPathFragments = options.KnownTempPathFragments
            .Where(fragment => !string.IsNullOrWhiteSpace(fragment))
            .Select(fragment => fragment.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList(),
    };
}
