namespace IntelliStorage.Core.Learning;

// A trained network plus the feature map it needs: from a file's facts to P(delete).
public sealed class DeletionPredictor
{
    // A file counts as "would delete" at or above this probability.
    public const double Threshold = 0.5;

    private readonly TrainedModel _model;
    private readonly IFeatureMap _features;

    public DeletionPredictor(TrainedModel model, IFeatureMap features)
    {
        if (!model.Metadata.FeatureNames.SequenceEqual(features.FeatureNames))
            throw new ArgumentException("The model was trained on a different feature set.", nameof(features));

        if (model.Network.InputSize != features.FeatureNames.Count)
            throw new ArgumentException("The network does not fit the given features.", nameof(model));

        _model = model;
        _features = features;
    }

    public ModelMetadata Metadata => _model.Metadata;

    // referenceUtc: The moment "days since ..." is measured against (normally now).
    public double Predict(FileFacts facts, DateTime referenceUtc) =>
        _model.Network.Predict(_features.Extract(facts, referenceUtc));

    // The same network with its feature map refitted on newer labels.
    public DeletionPredictor WithFeatures(IFeatureMap features) => new(_model, features);

    public static bool IsDelete(double probability) => probability >= Threshold;

    // Loads the saved model, or returns null with the reason in problem.
    public static DeletionPredictor? TryLoad(
        string modelPath,
        IReadOnlyList<TrainingExample> examples,
        out string? problem,
        IFeatureSpace? featureSpace = null)
    {
        featureSpace ??= FeatureSpaces.Default;

        var model = ModelStore.TryLoad(modelPath, featureSpace.FeatureNames, out problem);
        return model is null ? null : new DeletionPredictor(model, featureSpace.Fit(examples));
    }
}
