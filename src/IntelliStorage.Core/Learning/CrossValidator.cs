namespace IntelliStorage.Core.Learning;

/// <param name="Accuracy">Share of held-out files classified correctly.</param>
/// <param name="BalancedAccuracy">Mean of the recall on "keep" and on "would delete". Not fooled by a lopsided label mix.</param>
/// <param name="LogLoss">Cross-entropy of the held-out predictions (lower is better, 0.693 is a coin flip).</param>
/// <param name="MajorityBaselineAccuracy">Accuracy of always answering the more common label. The network is only useful if it beats this.</param>
public sealed record CrossValidationResult(
    int Folds,
    int ExampleCount,
    double Accuracy,
    double BalancedAccuracy,
    double LogLoss,
    double MajorityBaselineAccuracy);

/// <summary>
/// Stratified k-fold cross-validation: every label is predicted by a network that never saw it.
/// With only a few dozen labels a single train/test split would be too noisy to mean anything.
///
/// "Never saw it" has to hold for the <em>inputs</em> too, not just the labels, so the feature map is
/// fitted separately inside each fold from that fold's training examples only (see <see cref="IFeatureSpace"/>).
/// Building one feature matrix up front would be cheaper, but on a feature derived from other files'
/// labels it would quietly feed the held-out answers into the training vectors.
/// </summary>
public static class CrossValidator
{
    private const double Epsilon = 1e-12;

    /// <param name="featureSpace">Defaults to the per-file features of <see cref="FileFeatureSpace"/>.</param>
    /// <returns>The result, or null when there are not at least 2 examples of each label.</returns>
    public static CrossValidationResult? Evaluate(
        IReadOnlyList<TrainingExample> examples,
        int folds = 5,
        TrainingOptions? options = null,
        IFeatureSpace? featureSpace = null)
    {
        options ??= new TrainingOptions();
        featureSpace ??= FileFeatureSpace.Instance;

        var positives = Enumerable.Range(0, examples.Count).Where(i => examples[i].WouldDelete).ToList();
        var negatives = Enumerable.Range(0, examples.Count).Where(i => !examples[i].WouldDelete).ToList();

        var smallestClass = Math.Min(positives.Count, negatives.Count);
        if (smallestClass < 2)
            return null;

        folds = Math.Min(folds, smallestClass);

        // Deal each label's examples round-robin into the folds, so every fold has both labels.
        var random = new Random(options.Seed);
        var foldOf = new int[examples.Count];
        foreach (var group in new[] { positives, negatives })
        {
            var shuffled = group.OrderBy(_ => random.Next()).ToList();
            for (var rank = 0; rank < shuffled.Count; rank++)
                foldOf[shuffled[rank]] = rank % folds;
        }

        var predictions = new double[examples.Count];
        for (var fold = 0; fold < folds; fold++)
        {
            var trainIndexes = Enumerable.Range(0, examples.Count).Where(i => foldOf[i] != fold).ToList();
            var testIndexes = Enumerable.Range(0, examples.Count).Where(i => foldOf[i] == fold).ToList();

            // Fitted on the training half alone, then used for both halves.
            var map = featureSpace.Fit(trainIndexes.Select(i => examples[i]).ToList());

            var (network, _) = NetworkTrainer.Train(
                Dataset.FromExamples(trainIndexes.Select(i => examples[i]), map), options);

            foreach (var i in testIndexes)
                predictions[i] = network.Predict(map.Extract(examples[i].Facts, examples[i].CapturedAtUtc));
        }

        var correct = 0;
        var loss = 0.0;
        var truePositives = 0;
        var trueNegatives = 0;

        for (var i = 0; i < examples.Count; i++)
        {
            var isDelete = examples[i].WouldDelete;
            var predictedDelete = predictions[i] >= 0.5;

            if (isDelete == predictedDelete)
            {
                correct++;
                if (isDelete) truePositives++; else trueNegatives++;
            }

            var p = Math.Clamp(predictions[i], Epsilon, 1 - Epsilon);
            loss += -(isDelete ? Math.Log(p) : Math.Log(1 - p));
        }

        return new CrossValidationResult(
            folds,
            examples.Count,
            (double)correct / examples.Count,
            0.5 * ((double)truePositives / positives.Count + (double)trueNegatives / negatives.Count),
            loss / examples.Count,
            (double)Math.Max(positives.Count, negatives.Count) / examples.Count);
    }
}
