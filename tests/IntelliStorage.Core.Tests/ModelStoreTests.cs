using IntelliStorage.Core.Learning;

namespace IntelliStorage.Core.Tests;

public class ModelStoreTests
{
    private static readonly DateTime Now = new(2026, 10, 19, 12, 0, 0, DateTimeKind.Utc);

    private static TrainedModel Model(IReadOnlyList<string>? featureNames = null, int? inputSize = null) => new(
        new NeuralNetwork(inputSize ?? FeatureExtractor.FeatureCount, new[] { 6, 3 }, seed: 4),
        new ModelMetadata(featureNames ?? FeatureExtractor.FeatureNames, Now, ExampleCount: 42, TrainingLoss: 0.31, TrainingAccuracy: 0.9));

    /// <summary>These tests are about the store itself, so they all expect the plain per-file feature set.</summary>
    private static TrainedModel? Load(string path, out string? problem) =>
        ModelStore.TryLoad(path, FeatureExtractor.FeatureNames, out problem);

    [Fact]
    public void SaveThenLoad_GivesAModelThatPredictsExactlyTheSame()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-model-test-");
        try
        {
            var path = Path.Combine(dir.FullName, "nested", "model.json");
            var model = Model();

            ModelStore.Save(path, model);
            var loaded = Load(path, out var problem);

            Assert.Null(problem);
            Assert.NotNull(loaded);

            var input = Enumerable.Range(0, FeatureExtractor.FeatureCount).Select(i => i / 20.0).ToArray();
            Assert.Equal(model.Network.Predict(input), loaded.Network.Predict(input));
            Assert.Equal(42, loaded.Metadata.ExampleCount);
            Assert.Equal(Now, loaded.Metadata.TrainedAtUtc);
            Assert.Equal(FeatureExtractor.FeatureNames, loaded.Metadata.FeatureNames);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Save_OverwritesAnOldModelAndLeavesNoTemporaryFileBehind()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-model-test-");
        try
        {
            var path = Path.Combine(dir.FullName, "model.json");

            ModelStore.Save(path, Model());
            var second = new TrainedModel(new NeuralNetwork(FeatureExtractor.FeatureCount, new[] { 4 }, 99), Model().Metadata);
            ModelStore.Save(path, second);

            var loaded = Load(path, out _);
            Assert.NotNull(loaded);
            Assert.Equal(new[] { FeatureExtractor.FeatureCount, 4, 1 }, loaded.Network.LayerSizes);
            Assert.Equal(new[] { "model.json" }, Directory.GetFiles(dir.FullName).Select(Path.GetFileName));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void TryLoad_ReportsAMissingModel()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-model-test-");
        try
        {
            Assert.Null(Load(Path.Combine(dir.FullName, "model.json"), out var problem));
            Assert.Contains("No trained model", problem);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void TryLoad_RefusesAModelTrainedWithDifferentFeatures()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-model-test-");
        try
        {
            var path = Path.Combine(dir.FullName, "model.json");
            ModelStore.Save(path, Model(featureNames: new[] { "something_else" }));

            Assert.Null(Load(path, out var problem));
            Assert.Contains("different features", problem);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void TryLoad_RefusesAModelWithTheWrongInputSize()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-model-test-");
        try
        {
            var path = Path.Combine(dir.FullName, "model.json");
            ModelStore.Save(path, Model(inputSize: FeatureExtractor.FeatureCount + 3));

            Assert.Null(Load(path, out var problem));
            Assert.NotNull(problem);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("{ this is not json")]
    [InlineData("{}")]
    [InlineData("")]
    public void TryLoad_ReturnsNullInsteadOfThrowingForADamagedFile(string content)
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-model-test-");
        try
        {
            var path = Path.Combine(dir.FullName, "model.json");
            File.WriteAllText(path, content);

            Assert.Null(Load(path, out var problem));
            Assert.False(string.IsNullOrEmpty(problem));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void ATrainedModelSurvivesSavingAndLoading()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-model-test-");
        try
        {
            var examples = SyntheticUserTests.SyntheticUser(100, 8, 0.05);
            var (network, report) = NetworkTrainer.Train(Dataset.FromExamples(examples));
            var model = new TrainedModel(
                network,
                new ModelMetadata(FeatureExtractor.FeatureNames, Now, examples.Count, report.FinalLoss, report.Accuracy));
            var path = Path.Combine(dir.FullName, "model.json");

            ModelStore.Save(path, model);
            var loaded = Load(path, out _)!;

            var data = Dataset.FromExamples(examples);
            Assert.Equal(NetworkTrainer.Accuracy(network, data), NetworkTrainer.Accuracy(loaded.Network, data));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
