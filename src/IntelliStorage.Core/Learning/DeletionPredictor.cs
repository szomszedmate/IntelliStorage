namespace IntelliStorage.Core.Learning;

/// <summary>A trained network plus the feature extraction it needs: from a file's facts to P(delete).</summary>
public sealed class DeletionPredictor
{
    /// <summary>A file counts as "would delete" at or above this probability.</summary>
    public const double Threshold = 0.5;

    private readonly TrainedModel _model;

    public DeletionPredictor(TrainedModel model)
    {
        if (model.Network.InputSize != FeatureExtractor.FeatureCount)
            throw new ArgumentException("The network does not fit the current features.", nameof(model));

        _model = model;
    }

    public ModelMetadata Metadata => _model.Metadata;

    /// <param name="referenceUtc">The moment "days since ..." is measured against (normally now).</param>
    public double Predict(FileFacts facts, DateTime referenceUtc) =>
        _model.Network.Predict(FeatureExtractor.Extract(facts, referenceUtc));

    public static bool IsDelete(double probability) => probability >= Threshold;

    /// <summary>Loads the saved model, or returns null with the reason in <paramref name="problem"/>.</summary>
    public static DeletionPredictor? TryLoad(string modelPath, out string? problem)
    {
        var model = ModelStore.TryLoad(modelPath, out problem);
        return model is null ? null : new DeletionPredictor(model);
    }
}
