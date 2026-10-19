using IntelliStorage.Core.Learning;
using IntelliStorage.Core.Models;

namespace IntelliStorage.Core.Tests;

/// <summary>
/// A made-up user with clear habits (and a little inconsistency) answers the same kind of cards the
/// app shows. If the whole chain (features, dataset, network, cross-validation) works, the network
/// has to learn those habits better than the trivial "always keep" answer.
/// </summary>
public class SyntheticUserTests
{
    private static readonly DateTime Now = new(2026, 10, 19, 12, 0, 0, DateTimeKind.Utc);
    private static readonly string[] Extensions = { ".pdf", ".jpg", ".mp4", ".zip", ".exe", ".tmp", ".log", ".txt", ".docx" };

    internal static List<TrainingExample> SyntheticUser(int count, int seed, double noise)
    {
        var random = new Random(seed);
        var examples = new List<TrainingExample>();

        for (var i = 0; i < count; i++)
        {
            var extension = Extensions[random.Next(Extensions.Length)];
            var size = (long)Math.Pow(10, 3 + random.NextDouble() * 6.3);   // 1 KB .. ~2 GB
            var daysSinceAccess = random.Next(0, 700);
            var inTempFolder = random.NextDouble() < 0.15;

            var categories = ScanCategory.None;
            if (inTempFolder) categories |= ScanCategory.Temp;
            if (size >= 500L * 1024 * 1024) categories |= ScanCategory.LargeFile;
            if (daysSinceAccess >= 180) categories |= ScanCategory.StaleFile;
            if (categories == ScanCategory.None) categories = ScanCategory.Other;

            var stale = categories.HasFlag(ScanCategory.StaleFile);
            var large = categories.HasFlag(ScanCategory.LargeFile);

            // The user's habits.
            var wouldDelete =
                extension is ".tmp" or ".log" ||
                inTempFolder ||
                (extension is ".zip" or ".exe" && stale) ||
                (large && stale);

            if (random.NextDouble() < noise)
                wouldDelete = !wouldDelete;

            var facts = new FileFacts(
                $@"C:\Users\test\{(inTempFolder ? "Temp" : "Documents")}\file{i}{extension}",
                size,
                Now.AddDays(-daysSinceAccess),
                Now.AddDays(-daysSinceAccess - 5),
                extension,
                categories,
                HasDownloadSource: extension is ".zip" or ".exe" && random.NextDouble() < 0.7);

            examples.Add(new TrainingExample(Now, facts, wouldDelete));
        }

        return examples;
    }

    [Fact]
    public void TheNetworkLearnsTheUsersHabits_BetterThanAlwaysAnsweringTheCommonLabel()
    {
        var examples = SyntheticUser(count: 160, seed: 1, noise: 0.05);

        var result = CrossValidator.Evaluate(examples, folds: 5);

        Assert.NotNull(result);
        Assert.Equal(160, result.ExampleCount);
        Assert.True(result.Accuracy >= 0.80, $"accuracy {result.Accuracy:0.00}");
        Assert.True(result.Accuracy > result.MajorityBaselineAccuracy + 0.10,
            $"accuracy {result.Accuracy:0.00} vs baseline {result.MajorityBaselineAccuracy:0.00}");
        Assert.True(result.BalancedAccuracy >= 0.78, $"balanced accuracy {result.BalancedAccuracy:0.00}");
        Assert.True(result.LogLoss < 0.60, $"log loss {result.LogLoss:0.00}");
    }

    [Fact]
    public void ANetworkTrainedOnOneBatchGeneralisesToFilesItNeverSaw()
    {
        var train = SyntheticUser(count: 150, seed: 2, noise: 0.05);
        var unseen = SyntheticUser(count: 100, seed: 3, noise: 0.0);

        var (network, _) = NetworkTrainer.Train(Dataset.FromExamples(train));
        var test = Dataset.FromExamples(unseen);

        Assert.True(NetworkTrainer.Accuracy(network, test) >= 0.85);
    }

    [Fact]
    public void WithoutNoiseTheCrossValidatedResultIsNeverWorseThanWithNoise()
    {
        var clean = CrossValidator.Evaluate(SyntheticUser(120, 4, noise: 0.0));
        var noisy = CrossValidator.Evaluate(SyntheticUser(120, 4, noise: 0.25));

        Assert.NotNull(clean);
        Assert.NotNull(noisy);
        Assert.True(clean.Accuracy >= noisy.Accuracy);
    }

    [Fact]
    public void CrossValidation_NeedsAtLeastTwoExamplesOfEachLabel()
    {
        var facts = new FileFacts(@"C:\a.txt", 1, Now, Now, ".txt", ScanCategory.Other, false);
        var oneSided = Enumerable.Range(0, 10).Select(_ => new TrainingExample(Now, facts, false)).ToList();
        var almost = oneSided.Concat(new[] { new TrainingExample(Now, facts, true) }).ToList();

        Assert.Null(CrossValidator.Evaluate(oneSided));
        Assert.Null(CrossValidator.Evaluate(almost));
    }

    [Fact]
    public void CrossValidation_IsReproducible()
    {
        var examples = SyntheticUser(80, 6, noise: 0.1);

        Assert.Equal(CrossValidator.Evaluate(examples), CrossValidator.Evaluate(examples));
    }

    [Fact]
    public void CrossValidation_ReducesTheFoldCountWhenALabelIsRare()
    {
        var facts = new FileFacts(@"C:\a.txt", 1, Now, Now, ".txt", ScanCategory.Other, false);
        var examples = Enumerable.Range(0, 20).Select(_ => new TrainingExample(Now, facts, false))
            .Concat(Enumerable.Range(0, 3).Select(_ => new TrainingExample(Now, facts, true)))
            .ToList();

        var result = CrossValidator.Evaluate(examples, folds: 10);

        Assert.NotNull(result);
        Assert.Equal(3, result.Folds);
    }

    [Fact]
    public void Dataset_ComputesFeaturesAtTheMomentOfTheDecision()
    {
        var facts = new FileFacts(@"C:\a.txt", 1000, Now.AddDays(-10), Now.AddDays(-10), ".txt", ScanCategory.Other, false);
        var early = new TrainingExample(Now, facts, false);
        var later = new TrainingExample(Now.AddDays(100), facts, false);

        var data = Dataset.FromExamples(new[] { early, later });
        var accessIndex = FeatureExtractor.FeatureNames.ToList().IndexOf("days_since_access");

        Assert.Equal(2, data.Count);
        Assert.True(data.Inputs[1][accessIndex] > data.Inputs[0][accessIndex]);
        Assert.Equal(FeatureExtractor.FeatureCount, data.Inputs[0].Length);
    }
}
