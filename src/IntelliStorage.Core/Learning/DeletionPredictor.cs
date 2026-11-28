namespace IntelliStorage.Core.Learning;

/// <summary>A trained network plus the feature map it needs: from a file's facts to P(delete).</summary>
public sealed class DeletionPredictor
{
    /// <summary>A file counts as "would delete" at or above this probability.</summary>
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

    /// <param name="referenceUtc">The moment "days since ..." is measured against (normally now).</param>
    public double Predict(FileFacts facts, DateTime referenceUtc) =>
        _model.Network.Predict(_features.Extract(facts, referenceUtc));

    /// <summary>
    /// The same network with the feature map rebuilt from newer labels. The neighbourhood statistics of
    /// <see cref="FolderFeatureSpace"/> can then follow the user's latest answers immediately, while the
    /// weights only change when the model is trained again.
    /// </summary>
    public DeletionPredictor WithFeatures(IFeatureMap features) => new(_model, features);

    public static bool IsDelete(double probability) => probability >= Threshold;

    /// <summary>Loads the saved model, or returns null with the reason in <paramref name="problem"/>.</summary>
    /// <param name="examples">
    /// The labels the feature map is fitted on. A label-derived feature set keeps no state of its own in the
    /// model file: the stored answers are the source of truth, so the map is rebuilt from them on load.
    /// </param>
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
