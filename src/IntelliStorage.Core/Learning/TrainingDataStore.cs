using System.Text.Json;
using System.Text.Json.Serialization;
using IntelliStorage.Core.IO;

namespace IntelliStorage.Core.Learning;

/// <summary>
/// Append-only store of <see cref="TrainingExample"/>s, one JSON object per line (JSONL).
/// Append-only keeps it crash-tolerant: at worst the last line is truncated, and unreadable lines are skipped.
/// </summary>
public sealed class TrainingDataStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly object _lock = new();

    public TrainingDataStore(string directory)
    {
        Directory.CreateDirectory(directory);
        FilePath = Path.Combine(directory, "training-data.jsonl");
    }

    public string FilePath { get; }

    public void Append(TrainingExample example)
    {
        var line = JsonSerializer.Serialize(example, JsonOptions) + "\n";

        lock (_lock)
        {
            AppendOnlyText.Append(FilePath, line);
        }
    }

    public IReadOnlyList<TrainingExample> ReadAll()
    {
        var result = new List<TrainingExample>();

        lock (_lock)
        {
            if (!File.Exists(FilePath))
                return result;

            foreach (var line in File.ReadLines(FilePath))
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                try
                {
                    var example = JsonSerializer.Deserialize<TrainingExample>(line, JsonOptions);
                    if (example is not null)
                        result.Add(example);
                }
                catch (JsonException)
                {
                    // A truncated or hand-edited line must not make all other labels unreadable.
                }
            }
        }

        return result;
    }
}
