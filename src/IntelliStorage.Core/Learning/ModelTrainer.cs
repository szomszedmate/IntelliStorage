namespace IntelliStorage.Core.Learning;

public sealed record ModelTrainingResult(
    bool Succeeded,
    string Message,
    DeletionPredictor? Predictor,
    TrainingReport? Report,
    CrossValidationResult? Validation)
{
    /// <summary>The network has to be clearly better than always answering the more common label to be worth trusting.</summary>
    public bool BeatsBaseline =>
        Validation is not null && Validation.Accuracy >= Validation.MajorityBaselineAccuracy + 0.05;
}

/// <summary>Trains on everything the user has labeled, estimates how good the result is, and saves it.</summary>
public static class ModelTrainer
{
    /// <param name="featureSpace">Defaults to <see cref="FeatureSpaces.Default"/>.</param>
    public static ModelTrainingResult TrainAndSave(
        IReadOnlyList<TrainingExample> examples,
        string modelPath,
        DateTime nowUtc,
        TrainingOptions? options = null,
        IFeatureSpace? featureSpace = null)
    {
        featureSpace ??= FeatureSpaces.Default;

        var readiness = TrainingReadiness.Check(examples);
        if (!readiness.IsReady)
            return new ModelTrainingResult(false, readiness.Message, null, null, null);

        // The honest estimate comes from networks that never saw the examples they are tested on — inputs
        // included, which is why the fold does its own fitting rather than reusing the map built below.
        var validation = CrossValidator.Evaluate(examples, options: options, featureSpace: featureSpace);

        // The model that ships gets every label, since there is nothing left to hold out for it.
        var map = featureSpace.Fit(examples);

        var (network, report) = NetworkTrainer.Train(Dataset.FromExamples(examples, map), options);
        var model = new TrainedModel(
            network,
            new ModelMetadata(map.FeatureNames, nowUtc, examples.Count, report.FinalLoss, report.Accuracy));

        ModelStore.Save(modelPath, model);

        return new ModelTrainingResult(
            true,
            Describe(examples, report, validation),
            new DeletionPredictor(model, map),
            report,
            validation);
    }

    private static string Describe(IReadOnlyList<TrainingExample> examples, TrainingReport report, CrossValidationResult? validation)
    {
        var text = $"Trained on {examples.Count} labeled files ({report.Epochs} epochs). ";

        if (validation is null)
            return text + "There are not enough answers of both kinds for an honest accuracy estimate yet.";

        var majorityLabel = examples.Count(e => e.WouldDelete) * 2 >= examples.Count ? "would delete" : "keep";
        text += $"Cross-validated accuracy: {validation.Accuracy:P0} (balanced {validation.BalancedAccuracy:P0}). " +
                $"Always answering \"{majorityLabel}\" would score {validation.MajorityBaselineAccuracy:P0}.";

        if (validation.Accuracy < validation.MajorityBaselineAccuracy + 0.05)
            text += " Not clearly better than guessing yet, more labels will help.";

        return text;
    }
}
