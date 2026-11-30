using IntelliStorage.Core.Learning;
using IntelliStorage.Core.Models;

namespace IntelliStorage.Core.Tests;

// Checks that cross-validation never lets held-out labels into the training inputs.
public class FeatureLeakageTests
{
    private static readonly DateTime Now = new(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc);

    // Answers "what was this file labeled?" from the fitted set, or 0.5 when it has not seen the file.
    private sealed class LabelLookupFeatureSpace : IFeatureSpace
    {
        public IReadOnlyList<string> FeatureNames { get; } = new[] { "own_label" };

        // How many folds each path was fitted on, by path.
        public Dictionary<string, int> FitCounts { get; } = new(StringComparer.OrdinalIgnoreCase);

        public IFeatureMap Fit(IReadOnlyList<TrainingExample> trainingExamples)
        {
            var labels = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

            foreach (var example in trainingExamples)
            {
                labels[example.Facts.Path] = example.WouldDelete ? 1.0 : 0.0;
                FitCounts[example.Facts.Path] = FitCounts.GetValueOrDefault(example.Facts.Path) + 1;
            }

            return new Map(FeatureNames, labels);
        }

        private sealed class Map(IReadOnlyList<string> featureNames, Dictionary<string, double> labels) : IFeatureMap
        {
            public IReadOnlyList<string> FeatureNames { get; } = featureNames;

            public double[] Extract(FileFacts facts, DateTime referenceUtc) =>
                new[] { labels.TryGetValue(facts.Path, out var label) ? label : 0.5 };
        }
    }

    private static List<TrainingExample> Examples(int count)
    {
        var random = new Random(7);

        return Enumerable.Range(0, count).Select(i =>
        {
            var facts = new FileFacts(
                $@"C:\Users\test\Documents\file{i}.txt", 1000 + i, Now.AddDays(-i), Now.AddDays(-i), ".txt",
                ScanCategory.Other, HasDownloadSource: false);

            return new TrainingExample(Now, facts, WouldDelete: random.NextDouble() < 0.4);
        }).ToList();
    }

    [Fact]
    public void FittedOnEverything_TheLeakyFeatureIsPerfect_WhichIsWhyFittingMustHappenPerFold()
    {
        var examples = Examples(100);
        var map = new LabelLookupFeatureSpace().Fit(examples);

        var data = Dataset.FromExamples(examples, map);
        var (network, _) = NetworkTrainer.Train(data);

        // Every input is its own answer, so the network cannot help but be right.
        Assert.True(NetworkTrainer.Accuracy(network, data) > 0.99);
    }

    [Fact]
    public void CrossValidation_DoesNotLetTheHeldOutLabelsReachTheTrainingInputs()
    {
        var examples = Examples(100);

        var result = CrossValidator.Evaluate(examples, folds: 5, featureSpace: new LabelLookupFeatureSpace());

        Assert.NotNull(result);

        // Fitted per fold, the label-copying feature must be worthless.
        Assert.True(result.Accuracy < 0.75, $"accuracy {result.Accuracy:0.00} — a held-out label leaked into the inputs");
        Assert.True(result.Accuracy <= result.MajorityBaselineAccuracy + 0.05,
            $"accuracy {result.Accuracy:0.00} beats the baseline {result.MajorityBaselineAccuracy:0.00} on a feature that knows nothing");
    }

    [Fact]
    public void CrossValidation_FitsTheFeatureSpaceOnceWithoutEachFold()
    {
        var examples = Examples(50);
        var featureSpace = new LabelLookupFeatureSpace();

        CrossValidator.Evaluate(examples, folds: 5, featureSpace: featureSpace);

        // 5 folds, so every file is in the training half of 4 of them and withheld from exactly one.
        Assert.Equal(50, featureSpace.FitCounts.Count);
        Assert.All(featureSpace.FitCounts, entry => Assert.Equal(4, entry.Value));
    }
}
