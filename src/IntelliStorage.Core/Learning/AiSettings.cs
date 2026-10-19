using System.Text.Json;

namespace IntelliStorage.Core.Learning;

/// <summary>User-adjustable AI settings. Currently only where training data and the model are stored.</summary>
public sealed record AiSettings(string DataDirectory);

/// <summary>Reads and writes <see cref="AiSettings"/> as a small JSON file.</summary>
public sealed class AiSettingsStore(string filePath)
{
    public string FilePath { get; } = filePath;

    /// <summary>Returns the saved settings, or defaults when the file is missing or unreadable.</summary>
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
