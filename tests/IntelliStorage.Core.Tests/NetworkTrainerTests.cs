using IntelliStorage.Core.Learning;

namespace IntelliStorage.Core.Tests;

public class NetworkTrainerTests
{
    private static Dataset Data(double[][] inputs, double[] labels) =>
        new(inputs, labels, Enumerable.Repeat(1.0, labels.Length).ToArray());

    [Fact]
    public void BackPropagation_MatchesNumericalGradients()
    {
        // The most important test of hand-written training code: compare the analytic gradient with
        // (loss(w + h) - loss(w - h)) / 2h for every single weight and bias.
        var random = new Random(11);
        var inputs = Enumerable.Range(0, 8).Select(_ => Enumerable.Range(0, 3).Select(_ => random.NextDouble() * 2 - 1).ToArray()).ToArray();
        var labels = new double[] { 1, 0, 1, 1, 0, 0, 1, 0 };
        var data = new Dataset(inputs, labels, Enumerable.Repeat(1.0, 8).ToArray());
        var exampleWeights = new[] { 1.0, 2.0, 0.5, 1.5, 1.0, 3.0, 0.7, 1.2 };
        const double l2 = 0.01;

        var network = new NeuralNetwork(3, new[] { 4, 3 }, seed: 5);
        var gradW = network.Weights.Select(w => new double[w.Length]).ToArray();
        var gradB = network.Biases.Select(b => new double[b.Length]).ToArray();
        NetworkTrainer.ComputeLossAndGradients(network, data, exampleWeights, l2, gradW, gradB);

        double Loss()
        {
            var scratchW = network.Weights.Select(w => new double[w.Length]).ToArray();
            var scratchB = network.Biases.Select(b => new double[b.Length]).ToArray();
            return NetworkTrainer.ComputeLossAndGradients(network, data, exampleWeights, l2, scratchW, scratchB);
        }

        const double h = 1e-5;
        void Check(double[] parameters, double[] analytic, string name)
        {
            for (var i = 0; i < parameters.Length; i++)
            {
                var original = parameters[i];
                parameters[i] = original + h;
                var up = Loss();
                parameters[i] = original - h;
                var down = Loss();
                parameters[i] = original;

                var numerical = (up - down) / (2 * h);
                var tolerance = 1e-6 + 1e-4 * Math.Max(Math.Abs(numerical), Math.Abs(analytic[i]));
                Assert.True(Math.Abs(numerical - analytic[i]) <= tolerance, $"{name}[{i}]: analytic {analytic[i]} vs numerical {numerical}");
            }
        }

        for (var layer = 0; layer < network.Weights.Length; layer++)
        {
            Check(network.Weights[layer], gradW[layer], $"weights{layer}");
            Check(network.Biases[layer], gradB[layer], $"biases{layer}");
        }
    }

    [Fact]
    public void Train_LearnsALinearlySeparableRule()
    {
        var random = new Random(3);
        var inputs = Enumerable.Range(0, 60).Select(_ => new[] { random.NextDouble(), random.NextDouble() }).ToArray();
        var labels = inputs.Select(x => x[0] > 0.5 ? 1.0 : 0.0).ToArray();
        var data = Data(inputs, labels);

        var (network, report) = NetworkTrainer.Train(data);

        Assert.True(report.Accuracy >= 0.95, $"accuracy {report.Accuracy}");
        Assert.True(network.Predict(new[] { 0.95, 0.5 }) > 0.8);
        Assert.True(network.Predict(new[] { 0.05, 0.5 }) < 0.2);
    }

    [Fact]
    public void Train_LearnsXor_WhichNeedsTheHiddenLayer()
    {
        var data = Data(
            new[] { new[] { 0.0, 0 }, new[] { 0.0, 1 }, new[] { 1.0, 0 }, new[] { 1.0, 1 } },
            new[] { 0.0, 1, 1, 0 });
        var options = new TrainingOptions
        {
            HiddenSizes = new[] { 8 },
            LearningRate = 0.05,
            MaxEpochs = 4000,
            L2 = 0,
            EarlyStopPatience = int.MaxValue,
            Seed = 1,
        };

        var (_, report) = NetworkTrainer.Train(data, options);

        Assert.Equal(1.0, report.Accuracy);
    }

    [Fact]
    public void Train_BalancingClassesFindsTheRareLabelInLopsidedData()
    {
        // 90% "keep": always answering "keep" would be 90% accurate and completely useless.
        var random = new Random(9);
        var inputs = Enumerable.Range(0, 200).Select(_ => new[] { random.NextDouble() }).ToArray();
        var labels = inputs.Select(x => x[0] > 0.9 ? 1.0 : 0.0).ToArray();
        var data = Data(inputs, labels);

        var (network, _) = NetworkTrainer.Train(data, new TrainingOptions { BalanceClasses = true });

        var rare = inputs.Where(x => x[0] > 0.9).ToList();
        var recall = rare.Count(x => network.Predict(x) >= 0.5) / (double)rare.Count;
        Assert.True(recall >= 0.9, $"recall of the rare label: {recall}");
    }

    [Fact]
    public void Train_IsDeterministicForTheSameSeed()
    {
        var random = new Random(4);
        var inputs = Enumerable.Range(0, 40).Select(_ => new[] { random.NextDouble(), random.NextDouble() }).ToArray();
        var data = Data(inputs, inputs.Select(x => x[0] + x[1] > 1 ? 1.0 : 0.0).ToArray());
        var options = new TrainingOptions { MaxEpochs = 200, Seed = 5 };

        var first = NetworkTrainer.Train(data, options).Network.ToSnapshot();
        var second = NetworkTrainer.Train(data, options).Network.ToSnapshot();

        Assert.Equal(first.Weights, second.Weights);
        Assert.Equal(first.Biases, second.Biases);
    }

    [Fact]
    public void Train_StopsAtMaxEpochs_AndReportsTheEpochCount()
    {
        var data = Data(new[] { new[] { 0.0 }, new[] { 1.0 } }, new[] { 0.0, 1.0 });

        var (_, report) = NetworkTrainer.Train(data, new TrainingOptions { MaxEpochs = 1 });

        Assert.Equal(1, report.Epochs);
        Assert.True(double.IsFinite(report.FinalLoss));
    }

    [Fact]
    public void Train_StopsEarlyOnceNothingImprovesAnyMore()
    {
        var data = Data(new[] { new[] { 0.0 }, new[] { 1.0 } }, new[] { 0.0, 1.0 });

        var (_, report) = NetworkTrainer.Train(data, new TrainingOptions { MaxEpochs = 100_000, EarlyStopPatience = 20, MinImprovement = 1e-3 });

        Assert.True(report.Epochs < 100_000);
    }

    [Fact]
    public void Train_RefusesEmptyDataAndDataWithOnlyOneLabel()
    {
        Assert.Throws<InvalidOperationException>(() => NetworkTrainer.Train(Data(Array.Empty<double[]>(), Array.Empty<double>())));
        Assert.Throws<InvalidOperationException>(() => NetworkTrainer.Train(Data(new[] { new[] { 1.0 }, new[] { 2.0 } }, new[] { 1.0, 1.0 })));
        Assert.Throws<InvalidOperationException>(() => NetworkTrainer.Train(Data(new[] { new[] { 1.0 }, new[] { 2.0 } }, new[] { 0.0, 0.0 })));
    }

    [Fact]
    public void Train_SamplingWeightsOnlyMatterWhenAskedFor()
    {
        var inputs = new[] { new[] { 0.0 }, new[] { 0.2 }, new[] { 0.8 }, new[] { 1.0 } };
        var labels = new[] { 0.0, 0.0, 1.0, 1.0 };
        var weighted = new Dataset(inputs, labels, new[] { 1.0, 1.0, 5.0, 5.0 });
        var options = new TrainingOptions { MaxEpochs = 100, Seed = 2 };

        var ignored = NetworkTrainer.Train(weighted, options).Network.ToSnapshot();
        var plain = NetworkTrainer.Train(Data(inputs, labels), options).Network.ToSnapshot();
        var used = NetworkTrainer.Train(weighted, options with { UseSamplingWeights = true }).Network.ToSnapshot();

        Assert.Equal(plain.Weights, ignored.Weights);
        Assert.NotEqual(plain.Weights, used.Weights);
    }

    [Theory]
    [InlineData(10, 5, 5, false)]
    [InlineData(30, 25, 5, true)]
    [InlineData(30, 27, 3, false)]
    [InlineData(30, 3, 27, false)]
    [InlineData(20, 15, 5, true)]
    public void Readiness_NeedsEnoughLabelsOfBothKinds(int total, int keep, int delete, bool expectedReady)
    {
        var facts = new FileFacts(@"C:\a.txt", 1, DateTime.UtcNow, DateTime.UtcNow, ".txt", IntelliStorage.Core.Models.ScanCategory.Other, false);
        var examples = Enumerable.Range(0, keep).Select(_ => new TrainingExample(DateTime.UtcNow, facts, false))
            .Concat(Enumerable.Range(0, delete).Select(_ => new TrainingExample(DateTime.UtcNow, facts, true)))
            .ToList();
        Assert.Equal(total, examples.Count);

        var result = TrainingReadiness.Check(examples);

        Assert.Equal(expectedReady, result.IsReady);
        Assert.False(string.IsNullOrWhiteSpace(result.Message));
    }
}
