namespace IntelliStorage.Core.Learning;

/// <summary>A fitted feature set: turns one file's facts into the vector the network consumes.</summary>
public interface IFeatureMap
{
    IReadOnlyList<string> FeatureNames { get; }

    /// <param name="referenceUtc">The moment "days since ..." is measured against (decision time when replaying a stored example).</param>
    double[] Extract(FileFacts facts, DateTime referenceUtc);
}

/// <summary>
/// Builds an <see cref="IFeatureMap"/> from labeled examples.
///
/// Per-file features (size, age, extension, ...) ignore the labels entirely, so fitting is a no-op and
/// one map serves every example. A feature derived from <em>other files'</em> labels — a folder's keep
/// rate, say — must be fitted on the training examples alone: if held-out labels reach the training
/// vectors, cross-validation measures its own answers leaking back and reports an accuracy the model
/// can never reach on a freshly scanned folder. <see cref="CrossValidator"/> therefore re-fits inside
/// every fold, which is only safe as long as fitting happens here and not before the split.
/// </summary>
public interface IFeatureSpace
{
    IReadOnlyList<string> FeatureNames { get; }

    IFeatureMap Fit(IReadOnlyList<TrainingExample> trainingExamples);
}

public static class FeatureSpaces
{
    /// <summary>What the app trains and predicts with. The per-file features alone remain available for comparison.</summary>
    public static IFeatureSpace Default { get; } = new FolderFeatureSpace();
}

/// <summary>The feature set of <see cref="FeatureExtractor"/>: every number comes from the file itself.</summary>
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
