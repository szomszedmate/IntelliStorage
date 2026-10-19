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
/// </summary>
public static class CrossValidator
{
    private const double Epsilon = 1e-12;

    /// <returns>The result, or null when there are not at least 2 examples of each label.</returns>
    public static CrossValidationResult? Evaluate(
        IReadOnlyList<TrainingExample> examples,
        int folds = 5,
        TrainingOptions? options = null)
    {
        options ??= new TrainingOptions();

        var data = Dataset.FromExamples(examples);
        var positives = Enumerable.Range(0, data.Count).Where(i => data.Labels[i] >= 0.5).ToList();
        var negatives = Enumerable.Range(0, data.Count).Where(i => data.Labels[i] < 0.5).ToList();

        var smallestClass = Math.Min(positives.Count, negatives.Count);
        if (smallestClass < 2)
            return null;

        folds = Math.Min(folds, smallestClass);

        // Deal each label's examples round-robin into the folds, so every fold has both labels.
        var random = new Random(options.Seed);
        var foldOf = new int[data.Count];
        foreach (var group in new[] { positives, negatives })
        {
            var shuffled = group.OrderBy(_ => random.Next()).ToList();
            for (var rank = 0; rank < shuffled.Count; rank++)
                foldOf[shuffled[rank]] = rank % folds;
        }

        var predictions = new double[data.Count];
        for (var fold = 0; fold < folds; fold++)
        {
            var trainIndexes = Enumerable.Range(0, data.Count).Where(i => foldOf[i] != fold).ToList();
            var testIndexes = Enumerable.Range(0, data.Count).Where(i => foldOf[i] == fold).ToList();

            var (network, _) = NetworkTrainer.Train(Subset(data, trainIndexes), options);
            foreach (var i in testIndexes)
                predictions[i] = network.Predict(data.Inputs[i]);
        }

        var correct = 0;
        var loss = 0.0;
        var truePositives = 0;
        var trueNegatives = 0;

        for (var i = 0; i < data.Count; i++)
        {
            var isDelete = data.Labels[i] >= 0.5;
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
            data.Count,
            (double)correct / data.Count,
            0.5 * ((double)truePositives / positives.Count + (double)trueNegatives / negatives.Count),
            loss / data.Count,
            (double)Math.Max(positives.Count, negatives.Count) / data.Count);
    }

    private static Dataset Subset(Dataset data, IReadOnlyList<int> indexes) => new(
        indexes.Select(i => data.Inputs[i]).ToArray(),
        indexes.Select(i => data.Labels[i]).ToArray(),
        indexes.Select(i => data.SamplingWeights[i]).ToArray());
}
