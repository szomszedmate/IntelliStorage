using System.Text.Json;

namespace IntelliStorage.Core.Learning;

// User-adjustable AI settings.
public sealed record AiSettings(string DataDirectory, bool WatchRecycleBin = true);

// Reads and writes AiSettings as a small JSON file.
public sealed class AiSettingsStore(string filePath)
{
    public string FilePath { get; } = filePath;

    // Returns the saved settings, or defaults when the file is missing or unreadable.
    public AiSettings Load(string defaultDataDirectory)
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var settings = JsonSerializer.Deserialize<AiSettings>(File.ReadAllText(FilePath));
                if (settings is not null && !string.IsNullOrWhiteSpace(settings.DataDirectory))
                    return settings;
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

        return new AiSettings(defaultDataDirectory);
    }

    public void Save(AiSettings settings)
    {
        var directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        File.WriteAllText(FilePath, JsonSerializer.Serialize(settings));
    }
}
