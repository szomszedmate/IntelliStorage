namespace IntelliStorage.Core.Learning;

// A fitted feature set: turns one file's facts into the vector the network consumes.
public interface IFeatureMap
{
    IReadOnlyList<string> FeatureNames { get; }

    // referenceUtc: The moment "days since ..." is measured against (decision time when replaying a stored example).
    double[] Extract(FileFacts facts, DateTime referenceUtc);
}

// Builds a feature map from labeled examples; fit it on training data only.
public interface IFeatureSpace
{
    IReadOnlyList<string> FeatureNames { get; }

    IFeatureMap Fit(IReadOnlyList<TrainingExample> trainingExamples);
}

public static class FeatureSpaces
{
    // What the app trains and predicts with. The per-file features alone remain available for comparison.
    public static IFeatureSpace Default { get; } = new FolderFeatureSpace();
}

// The feature set of FeatureExtractor: every number comes from the file itself.
public sealed class FileFeatureSpace : IFeatureSpace, IFeatureMap
{
    public static FileFeatureSpace Instance { get; } = new();

    public IReadOnlyList<string> FeatureNames => FeatureExtractor.FeatureNames;

    // Nothing to learn: a label cannot influence a per-file feature, so the same map fits every fold.
    public IFeatureMap Fit(IReadOnlyList<TrainingExample> trainingExamples) => this;

    public double[] Extract(FileFacts facts, DateTime referenceUtc)
    {
        var features = FeatureExtractor.Extract(facts, referenceUtc);
        var result = new double[features.Length];

        for (var i = 0; i < features.Length; i++)
            result[i] = features[i];

        return result;
    }
}
