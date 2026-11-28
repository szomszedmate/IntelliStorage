using System.Text.Json;

namespace IntelliStorage.Core.Learning;

public sealed record ModelMetadata(
    IReadOnlyList<string> FeatureNames,
    DateTime TrainedAtUtc,
    int ExampleCount,
    double TrainingLoss,
    double TrainingAccuracy);

public sealed record TrainedModel(NeuralNetwork Network, ModelMetadata Metadata);

/// <summary>
/// Saves and loads a trained model as readable JSON (the network is tiny, so no binary format is needed).
/// The feature names are stored too: a model trained on a different feature set is refused instead of
/// silently producing nonsense after the features change.
/// </summary>
public static class ModelStore
{
    private const int FormatVersion = 1;

    private sealed record ModelFile(
        int Version,
        ModelMetadata Metadata,
        NetworkSnapshot Network);

    public static void Save(string path, TrainedModel model)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var json = JsonSerializer.Serialize(
            new ModelFile(FormatVersion, model.Metadata, model.Network.ToSnapshot()),
            new JsonSerializerOptions { WriteIndented = true });

        // Write next to the target and swap, so a crash never leaves a half-written model behind.
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, json);
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>Returns null (with the reason in <paramref name="problem"/>) if there is no usable model.</summary>
    /// <param name="expectedFeatureNames">The feature set the caller is going to feed it, normally an <see cref="IFeatureSpace"/>'s.</param>
    public static TrainedModel? TryLoad(string path, IReadOnlyList<string> expectedFeatureNames, out string? problem)
    {
        problem = null;

        if (!File.Exists(path))
        {
            problem = "No trained model yet.";
            return null;
        }

        try
        {
            var file = JsonSerializer.Deserialize<ModelFile>(File.ReadAllText(path));
            if (file?.Metadata is null || file.Network is null)
            {
                problem = "The model file is incomplete.";
                return null;
            }

            if (file.Version != FormatVersion)
            {
                problem = $"The model file has an unsupported version ({file.Version}).";
                return null;
            }

            if (!file.Metadata.FeatureNames.SequenceEqual(expectedFeatureNames))
            {
                problem = "The model was trained with different features and must be trained again.";
                return null;
            }

            var network = NeuralNetwork.FromSnapshot(file.Network);
            if (network.InputSize != expectedFeatureNames.Count)
            {
                problem = "The model does not fit the current features and must be trained again.";
                return null;
            }

            return new TrainedModel(network, file.Metadata);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            problem = $"The model file could not be read: {ex.Message}";
            return null;
        }
    }
}
