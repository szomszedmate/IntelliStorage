using IntelliStorage.Core.Learning;

namespace IntelliStorage.Core.Tests;

public class NeuralNetworkTests
{
    private static NeuralNetwork Network(int seed = 1) => new(inputSize: 4, hiddenSizes: new[] { 5, 3 }, seed);

    [Fact]
    public void LayerSizes_AreInputHiddenAndASingleOutput()
    {
        Assert.Equal(new[] { 4, 5, 3, 1 }, Network().LayerSizes);
        Assert.Equal(4, Network().InputSize);
    }

    [Fact]
    public void Predict_ReturnsAProbabilityBetweenZeroAndOne()
    {
        var network = Network();

        foreach (var input in new[] { new[] { 0.0, 0, 0, 0 }, new[] { 1.0, 1, 1, 1 }, new[] { 0.3, 0.9, 0.1, 0.5 } })
            Assert.InRange(network.Predict(input), 0.0, 1.0);
    }

    [Fact]
    public void SameSeedGivesTheSameNetwork_DifferentSeedsDiffer()
    {
        var input = new[] { 0.3, 0.9, 0.1, 0.5 };

        Assert.Equal(Network(7).Predict(input), Network(7).Predict(input));
        Assert.NotEqual(Network(7).Predict(input), Network(8).Predict(input));
    }

    [Fact]
    public void Predict_RejectsTheWrongNumberOfInputs()
    {
        Assert.Throws<ArgumentException>(() => Network().Predict(new[] { 1.0, 2.0 }));
    }

    [Fact]
    public void Predict_StaysFiniteForExtremeInputs()
    {
        var network = Network();

        Assert.True(double.IsFinite(network.Predict(new[] { 1e6, 1e6, 1e6, 1e6 })));
        Assert.True(double.IsFinite(network.Predict(new[] { -1e6, -1e6, -1e6, -1e6 })));
    }

    [Fact]
    public void Sigmoid_DoesNotOverflowForLargeMagnitudes()
    {
        Assert.Equal(1.0, NeuralNetwork.Sigmoid(1000), precision: 12);
        Assert.Equal(0.0, NeuralNetwork.Sigmoid(-1000), precision: 12);
        Assert.Equal(0.5, NeuralNetwork.Sigmoid(0), precision: 12);
    }

    [Fact]
    public void Snapshot_RoundTripsToAnIdenticalNetwork()
    {
        var original = Network(3);
        var restored = NeuralNetwork.FromSnapshot(original.ToSnapshot());
        var input = new[] { 0.2, 0.4, 0.6, 0.8 };

        Assert.Equal(original.Predict(input), restored.Predict(input));
    }

    [Fact]
    public void Snapshot_IsACopy_SoChangingItDoesNotChangeTheNetwork()
    {
        var network = Network(3);
        var input = new[] { 0.2, 0.4, 0.6, 0.8 };
        var before = network.Predict(input);

        var snapshot = network.ToSnapshot();
        snapshot.Weights[0][0] += 100;

        Assert.Equal(before, network.Predict(input));
    }

    [Fact]
    public void FromSnapshot_RejectsInconsistentData()
    {
        var good = Network().ToSnapshot();

        Assert.Throws<InvalidDataException>(() => NeuralNetwork.FromSnapshot(good with { LayerSizes = new[] { 4, 5, 3, 2 } }));
        Assert.Throws<InvalidDataException>(() => NeuralNetwork.FromSnapshot(good with { Weights = good.Weights.Take(2).ToArray() }));

        var wrongSize = good with { Weights = good.Weights.Select(w => w.ToArray()).ToArray() };
        wrongSize.Weights[1] = new double[3];
        Assert.Throws<InvalidDataException>(() => NeuralNetwork.FromSnapshot(wrongSize));

        var notFinite = good with { Biases = good.Biases.Select(b => b.ToArray()).ToArray() };
        notFinite.Biases[0][0] = double.NaN;
        Assert.Throws<InvalidDataException>(() => NeuralNetwork.FromSnapshot(notFinite));
    }

    [Fact]
    public void Constructor_RejectsNonsensicalLayouts()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new NeuralNetwork(0, new[] { 4 }, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new NeuralNetwork(3, new[] { 4, 0 }, 1));
    }
}
