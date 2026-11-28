using IntelliStorage.Core.Learning;
using IntelliStorage.Core.Models;

namespace IntelliStorage.Core.Tests;

public class PredictionAndAgreementTests
{
    private static readonly DateTime Now = new(2026, 10, 19, 12, 0, 0, DateTimeKind.Utc);

    private static FileFacts Facts(string path = @"C:\a.txt") =>
        new(path, 1000, Now, Now, ".txt", ScanCategory.Other, false);

    private static TrainingExample Example(bool wouldDelete, double? prediction, double weight = 1.0) =>
        new(Now, Facts(), wouldDelete, prediction, "Other", weight);

    // ----- AgreementTracker -----

    [Fact]
    public void Tracker_StartsEmpty()
    {
        var snapshot = new AgreementTracker().Snapshot;

        Assert.Equal(0, snapshot.Count);
        Assert.False(snapshot.HasEnoughData);
        Assert.False(snapshot.BeatsBaseline);
    }

    [Fact]
    public void Tracker_IgnoresDecisionsMadeWithoutAModel()
    {
        var tracker = new AgreementTracker();

        tracker.Add(Example(true, prediction: null));
        tracker.Add(Example(false, prediction: null));

        Assert.Equal(0, tracker.Snapshot.Count);
    }

    [Fact]
    public void Tracker_CountsAgreementAtTheHalfThreshold()
    {
        var tracker = new AgreementTracker();

        tracker.Add(Example(wouldDelete: true, prediction: 0.9));   // agree
        tracker.Add(Example(wouldDelete: false, prediction: 0.1));  // agree
        tracker.Add(Example(wouldDelete: true, prediction: 0.5));   // exactly 0.5 counts as "would delete": agree
        tracker.Add(Example(wouldDelete: false, prediction: 0.8));  // disagree

        var snapshot = tracker.Snapshot;
        Assert.Equal(4, snapshot.Count);
        Assert.Equal(3, snapshot.Agreed);
        Assert.Equal(0.75, snapshot.WeightedRate, precision: 10);
    }

    [Fact]
    public void Tracker_OnlyLooksAtTheMostRecentDecisions()
    {
        var tracker = new AgreementTracker(windowSize: 4);

        for (var i = 0; i < 6; i++)
            tracker.Add(Example(wouldDelete: true, prediction: 0.1));   // old, all disagree
        for (var i = 0; i < 4; i++)
            tracker.Add(Example(wouldDelete: true, prediction: 0.9));   // recent, all agree

        var snapshot = tracker.Snapshot;
        Assert.Equal(4, snapshot.Count);
        Assert.Equal(1.0, snapshot.WeightedRate, precision: 10);
    }

    [Fact]
    public void Tracker_CorrectsForTheSkewedSampling()
    {
        // The network is right on the rare, over-sampled kind (weight 0.2) and wrong on the common one (weight 1.8).
        var tracker = new AgreementTracker();
        tracker.Add(Example(wouldDelete: true, prediction: 0.9, weight: 0.2));   // agree, but over-represented in the sample
        tracker.Add(Example(wouldDelete: false, prediction: 0.9, weight: 1.8));  // disagree, under-represented

        var snapshot = tracker.Snapshot;
        Assert.Equal(0.5, (double)snapshot.Agreed / snapshot.Count);       // the raw count says 50%
        Assert.Equal(0.2 / 2.0, snapshot.WeightedRate, precision: 10);     // what a typical folder would give: 10%
    }

    [Fact]
    public void Tracker_ReportsWhatAlwaysGuessingTheCommonLabelWouldHaveScored()
    {
        var tracker = new AgreementTracker();
        for (var i = 0; i < 8; i++)
            tracker.Add(Example(wouldDelete: false, prediction: 0.1));
        for (var i = 0; i < 2; i++)
            tracker.Add(Example(wouldDelete: true, prediction: 0.9));

        Assert.Equal(0.8, tracker.Snapshot.MajorityBaselineRate, precision: 10);
    }

    [Fact]
    public void Snapshot_OnlyBeatsTheBaselineWithEnoughDataAndAClearMargin()
    {
        var few = new AgreementSnapshot(Count: 5, Agreed: 5, WeightedRate: 1.0, MajorityBaselineRate: 0.5);
        var marginal = new AgreementSnapshot(Count: 40, Agreed: 30, WeightedRate: 0.78, MajorityBaselineRate: 0.75);
        var clear = new AgreementSnapshot(Count: 40, Agreed: 36, WeightedRate: 0.90, MajorityBaselineRate: 0.60);

        Assert.False(few.HasEnoughData);
        Assert.False(few.BeatsBaseline);
        Assert.False(marginal.BeatsBaseline);
        Assert.True(clear.BeatsBaseline);
    }

    [Fact]
    public void Tracker_FromExamples_GivesTheSameResultAsAddingOneByOne()
    {
        var examples = Enumerable.Range(0, 30).Select(i => Example(i % 3 == 0, prediction: i % 2 == 0 ? 0.8 : 0.2, weight: 1 + i % 4)).ToList();

        var incremental = new AgreementTracker(20);
        foreach (var example in examples)
            incremental.Add(example);

        Assert.Equal(incremental.Snapshot, AgreementTracker.FromExamples(examples, 20).Snapshot);
    }

    [Fact]
    public void Tracker_TreatsAnInvalidWeightAsOne()
    {
        var tracker = new AgreementTracker();
        tracker.Add(Example(true, 0.9, weight: double.NaN));
        tracker.Add(Example(false, 0.9, weight: -3));

        Assert.Equal(0.5, tracker.Snapshot.WeightedRate, precision: 10);
    }

    // ----- DecisionFeedback -----

    [Fact]
    public void Feedback_RevealsTheGuessAfterTheAnswer()
    {
        Assert.Contains("✓ Agreed", DecisionFeedback.Describe(Example(wouldDelete: true, prediction: 0.9)));
        Assert.Contains("✗ Disagreed", DecisionFeedback.Describe(Example(wouldDelete: true, prediction: 0.1)));
        Assert.Contains("no trained network", DecisionFeedback.Describe(Example(wouldDelete: true, prediction: null)));
    }

    [Fact]
    public void Feedback_NamesBothSidesButDoesNotPretendTheProbabilityIsAConfidence()
    {
        var text = DecisionFeedback.Describe(Example(wouldDelete: false, prediction: 0.87));

        Assert.Contains("guessed: would delete", text);
        Assert.Contains("You said: keep", text);
        Assert.DoesNotContain("87", text);
        Assert.DoesNotContain("%", text);
    }

    // ----- TrainingSession records the guess -----

    [Fact]
    public void Session_RecordsTheGuessMadeBeforeTheAnswer_AndAsksOncePerCard()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-predsession-test-");
        try
        {
            var asked = new List<string>();
            var sampler = new StratifiedSampler(new[] { Facts(@"C:\1.txt"), Facts(@"C:\2.txt") }, random: new Random(1));
            var session = new TrainingSession(
                sampler,
                new TrainingDataStore(dir.FullName),
                () => Now,
                facts => { asked.Add(facts.Path); return 0.73; });

            Assert.Equal(0.73, session.CurrentPrediction);
            Assert.Single(asked);

            var saved = session.Decide(wouldDelete: false);

            Assert.Equal(0.73, saved.ModelPrediction);
            Assert.Equal(2, asked.Count);                      // asked again only for the next card
            Assert.Equal(0.73, new TrainingDataStore(dir.FullName).ReadAll().Single().ModelPrediction);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Session_WithoutAModelRecordsNoGuess()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-predsession-test-");
        try
        {
            var session = new TrainingSession(
                new StratifiedSampler(new[] { Facts() }, random: new Random(1)),
                new TrainingDataStore(dir.FullName),
                () => Now);

            Assert.Null(session.CurrentPrediction);
            Assert.Null(session.Decide(true).ModelPrediction);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    // ----- DeletionPredictor and ModelTrainer -----

    [Fact]
    public void Predictor_GivesTheSameAnswerAsTheNetworkOnTheExtractedFeatures()
    {
        var network = new NeuralNetwork(FeatureExtractor.FeatureCount, new[] { 6 }, seed: 3);
        var predictor = new DeletionPredictor(
            new TrainedModel(network, new ModelMetadata(FeatureExtractor.FeatureNames, Now, 10, 0.5, 0.9)),
            FileFeatureSpace.Instance);
        var facts = Facts();

        Assert.Equal(network.Predict(FeatureExtractor.Extract(facts, Now)), predictor.Predict(facts, Now));
    }

    [Fact]
    public void Predictor_RefusesANetworkThatDoesNotFitTheFeatures()
    {
        var wrong = new TrainedModel(
            new NeuralNetwork(FeatureExtractor.FeatureCount + 1, new[] { 4 }, 1),
            new ModelMetadata(FeatureExtractor.FeatureNames, Now, 1, 0, 0));

        Assert.Throws<ArgumentException>(() => new DeletionPredictor(wrong, FileFeatureSpace.Instance));
    }

    [Fact]
    public void Trainer_RefusesToTrainWithTooFewLabels_AndSavesNothing()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-trainer-test-");
        try
        {
            var path = Path.Combine(dir.FullName, "model.json");
            var examples = Enumerable.Range(0, 6).Select(i => Example(i % 2 == 0, null)).ToList();

            var result = ModelTrainer.TrainAndSave(examples, path, Now);

            Assert.False(result.Succeeded);
            Assert.Null(result.Predictor);
            Assert.Contains("at least", result.Message);
            Assert.False(File.Exists(path));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Trainer_TrainsSavesAndReportsAnHonestEstimate()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-trainer-test-");
        try
        {
            var path = Path.Combine(dir.FullName, "model.json");
            var examples = SyntheticUserTests.SyntheticUser(count: 100, seed: 2, noise: 0.05);

            var result = ModelTrainer.TrainAndSave(examples, path, Now);

            Assert.True(result.Succeeded);
            Assert.NotNull(result.Validation);
            Assert.True(result.BeatsBaseline, result.Message);
            Assert.Contains("Cross-validated accuracy", result.Message);
            Assert.Contains("would score", result.Message);

            // What was saved is what a fresh start would load: the neighbourhood features are refitted
            // from the stored answers, so the reloaded predictor has to agree to the digit.
            var loaded = DeletionPredictor.TryLoad(path, examples, out var problem);
            Assert.Null(problem);
            Assert.NotNull(loaded);
            Assert.Equal(100, loaded.Metadata.ExampleCount);

            var facts = examples[0].Facts;
            Assert.Equal(result.Predictor!.Predict(facts, Now), loaded.Predict(facts, Now));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Trainer_AdmitsWhenTheNetworkIsNotBetterThanGuessing()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-trainer-test-");
        try
        {
            // Answers that have nothing to do with the files: nothing to learn.
            var random = new Random(5);
            var examples = SyntheticUserTests.SyntheticUser(60, 7, 0.0)
                .Select(e => e with { WouldDelete = random.NextDouble() < 0.5 })
                .ToList();

            var result = ModelTrainer.TrainAndSave(examples, Path.Combine(dir.FullName, "model.json"), Now);

            Assert.True(result.Succeeded);
            Assert.False(result.BeatsBaseline);
            Assert.Contains("Not clearly better than guessing", result.Message);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
