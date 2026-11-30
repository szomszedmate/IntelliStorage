using System.Text.Json;

namespace IntelliStorage.Core.Analysis;

// Reads and writes the analysis thresholds as a small JSON file.
public sealed class AnalysisOptionsStore(string filePath)
{
    public string FilePath { get; } = filePath;

    // What was saved, or the defaults when the file is missing, unreadable or nonsensical.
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

    // Clamps nonsensical values, so a damaged file cannot make every file match.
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
