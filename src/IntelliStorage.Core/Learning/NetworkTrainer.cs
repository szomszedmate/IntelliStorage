namespace IntelliStorage.Core.Learning;

/// <summary>Training data as numbers: one input vector, label (1 = would delete) and sampling weight per example.</summary>
public sealed record Dataset(double[][] Inputs, double[] Labels, double[] SamplingWeights)
{
    public int Count => Inputs.Length;

    /// <summary>Features are computed at the moment the user decided, so a stored example always gives the same vector.</summary>
    public static Dataset FromExamples(IEnumerable<TrainingExample> examples) =>
        FromExamples(examples, FileFeatureSpace.Instance);

    /// <param name="map">
    /// The feature map to apply. It must already be fitted — on a label-derived feature set, fitting it on
    /// the examples being converted here would put their own labels into their own inputs.
    /// </param>
    public static Dataset FromExamples(IEnumerable<TrainingExample> examples, IFeatureMap map)
    {
        var list = examples.ToList();

        return new Dataset(
            list.Select(e => map.Extract(e.Facts, e.CapturedAtUtc)).ToArray(),
            list.Select(e => e.WouldDelete ? 1.0 : 0.0).ToArray(),
            list.Select(e => e.SamplingWeight).ToArray());
    }
}

public sealed record TrainingOptions
{
    public IReadOnlyList<int> HiddenSizes { get; init; } = new[] { 16, 8 };

    public int MaxEpochs { get; init; } = 1500;

    public double LearningRate { get; init; } = 0.01;

    /// <summary>Weight decay. With only a few dozen labels it is the main protection against memorizing noise.</summary>
    public double L2 { get; init; } = 0.001;

    public int Seed { get; init; } = 42;

    /// <summary>Most files are "keep": without this the network could score well by always answering "keep".</summary>
    public bool BalanceClasses { get; init; } = true;

    /// <summary>Also weight examples by how over/under-sampled their stratum was. Off by default.</summary>
    public bool UseSamplingWeights { get; init; } = false;

    /// <summary>Stop when the objective has not improved by <see cref="MinImprovement"/> for this many epochs.</summary>
    public int EarlyStopPatience { get; init; } = 100;

    public double MinImprovement { get; init; } = 1e-7;
}

/// <param name="FinalLoss">Weighted cross-entropy plus the weight-decay term, the quantity being minimised.</param>
/// <param name="Accuracy">Share of training examples classified correctly at a 0.5 threshold.</param>
public sealed record TrainingReport(int Epochs, double FinalLoss, double Accuracy);

public sealed record TrainingReadinessResult(bool IsReady, string Message);

public static class TrainingReadiness
{
    public const int MinTotal = 20;
    public const int MinPerClass = 5;

    /// <summary>A network trained on a handful of labels (or only one kind) would be noise.</summary>
    public static TrainingReadinessResult Check(IReadOnlyCollection<TrainingExample> examples)
    {
        var delete = examples.Count(e => e.WouldDelete);
        var keep = examples.Count - delete;

        if (examples.Count < MinTotal)
            return new TrainingReadinessResult(false, $"Needs at least {MinTotal} labeled files (have {examples.Count}).");

        if (delete < MinPerClass || keep < MinPerClass)
            return new TrainingReadinessResult(false, $"Needs at least {MinPerClass} \"keep\" and {MinPerClass} \"would delete\" answers (have {keep} and {delete}).");

        return new TrainingReadinessResult(true, "Enough labeled files to train.");
    }
}

/// <summary>Full-batch training with Adam on a weighted binary cross-entropy loss.</summary>
public static class NetworkTrainer
{
    private const double Epsilon = 1e-12;

    /// <exception cref="InvalidOperationException">No data, only one class present, or the training diverged.</exception>
    public static (NeuralNetwork Network, TrainingReport Report) Train(Dataset data, TrainingOptions? options = null)
    {
        options ??= new TrainingOptions();

        if (data.Count == 0)
            throw new InvalidOperationException("There is no training data.");

        var positives = data.Labels.Count(l => l >= 0.5);
        if (positives == 0 || positives == data.Count)
            throw new InvalidOperationException("Training needs both \"keep\" and \"would delete\" examples.");

        var network = new NeuralNetwork(data.Inputs[0].Length, options.HiddenSizes, options.Seed);
        var weights = ExampleWeights(data, options);

        var gradW = network.Weights.Select(w => new double[w.Length]).ToArray();
        var gradB = network.Biases.Select(b => new double[b.Length]).ToArray();
        var momentW = network.Weights.Select(w => new double[w.Length]).ToArray();
        var momentB = network.Biases.Select(b => new double[b.Length]).ToArray();
        var varianceW = network.Weights.Select(w => new double[w.Length]).ToArray();
        var varianceB = network.Biases.Select(b => new double[b.Length]).ToArray();

        const double beta1 = 0.9, beta2 = 0.999, adamEpsilon = 1e-8;
        var best = double.MaxValue;
        var sinceImprovement = 0;
        var loss = double.NaN;
        var epochs = 0;

        for (var epoch = 1; epoch <= options.MaxEpochs; epoch++)
        {
            epochs = epoch;
            loss = ComputeLossAndGradients(network, data, weights, options.L2, gradW, gradB);

            if (!double.IsFinite(loss))
                throw new InvalidOperationException("Training diverged (the loss is not a finite number). Try a smaller learning rate.");

            if (loss < best - options.MinImprovement)
            {
                best = loss;
                sinceImprovement = 0;
            }
            else if (++sinceImprovement >= options.EarlyStopPatience)
            {
                break;
            }

            var correction1 = 1 - Math.Pow(beta1, epoch);
            var correction2 = 1 - Math.Pow(beta2, epoch);

            for (var layer = 0; layer < network.Weights.Length; layer++)
            {
                AdamStep(network.Weights[layer], gradW[layer], momentW[layer], varianceW[layer]);
                AdamStep(network.Biases[layer], gradB[layer], momentB[layer], varianceB[layer]);
            }

            void AdamStep(double[] parameters, double[] gradient, double[] m, double[] v)
            {
                for (var i = 0; i < parameters.Length; i++)
                {
                    m[i] = beta1 * m[i] + (1 - beta1) * gradient[i];
                    v[i] = beta2 * v[i] + (1 - beta2) * gradient[i] * gradient[i];
                    parameters[i] -= options.LearningRate * (m[i] / correction1) / (Math.Sqrt(v[i] / correction2) + adamEpsilon);
                }
            }
        }

        return (network, new TrainingReport(epochs, loss, Accuracy(network, data)));
    }

    public static double Accuracy(NeuralNetwork network, Dataset data)
    {
        var correct = 0;
        for (var i = 0; i < data.Count; i++)
        {
            var predictedDelete = network.Predict(data.Inputs[i]) >= 0.5;
            if (predictedDelete == data.Labels[i] >= 0.5)
                correct++;
        }

        return data.Count == 0 ? 0 : (double)correct / data.Count;
    }

    private static double[] ExampleWeights(Dataset data, TrainingOptions options)
    {
        var positives = data.Labels.Count(l => l >= 0.5);
        var negatives = data.Count - positives;

        // Each class gets half of the total influence, whatever its size.
        double positiveWeight = options.BalanceClasses ? data.Count / (2.0 * positives) : 1;
        double negativeWeight = options.BalanceClasses ? data.Count / (2.0 * negatives) : 1;

        var weights = new double[data.Count];
        for (var i = 0; i < data.Count; i++)
        {
            weights[i] = data.Labels[i] >= 0.5 ? positiveWeight : negativeWeight;
            if (options.UseSamplingWeights)
                weights[i] *= data.SamplingWeights[i];
        }

        return weights;
    }

    /// <summary>
    /// Objective = weighted mean cross-entropy + (l2 / 2) * sum of squared weights.
    /// Fills the gradients by back-propagation and returns the objective.
    /// </summary>
    internal static double ComputeLossAndGradients(
        NeuralNetwork network,
        Dataset data,
        double[] exampleWeights,
        double l2,
        double[][] gradW,
        double[][] gradB)
    {
        foreach (var g in gradW) Array.Clear(g);
        foreach (var g in gradB) Array.Clear(g);

        var sizes = network.LayerSizes;
        var layers = network.Weights.Length;
        var totalWeight = exampleWeights.Sum();
        var loss = 0.0;

        for (var n = 0; n < data.Count; n++)
        {
            var activations = network.Forward(data.Inputs[n]);
            var label = data.Labels[n];
            var weight = exampleWeights[n];
            var p = Math.Clamp(activations[layers][0], Epsilon, 1 - Epsilon);

            loss += -weight * (label * Math.Log(p) + (1 - label) * Math.Log(1 - p));

            // For a sigmoid output with cross-entropy the pre-activation gradient is simply (p - y).
            var delta = new[] { (activations[layers][0] - label) * weight };

            for (var layer = layers - 1; layer >= 0; layer--)
            {
                var inSize = sizes[layer];
                var outSize = sizes[layer + 1];
                var previous = activations[layer];

                for (var o = 0; o < outSize; o++)
                {
                    gradB[layer][o] += delta[o];
                    var offset = o * inSize;
                    for (var i = 0; i < inSize; i++)
                        gradW[layer][offset + i] += delta[o] * previous[i];
                }

                if (layer == 0)
                    break;

                var nextDelta = new double[inSize];
                for (var i = 0; i < inSize; i++)
                {
                    if (previous[i] <= 0) // ReLU derivative
                        continue;

                    var sum = 0.0;
                    for (var o = 0; o < outSize; o++)
                        sum += network.Weights[layer][o * inSize + i] * delta[o];

                    nextDelta[i] = sum;
                }

                delta = nextDelta;
            }
        }

        loss /= totalWeight;
        var squares = 0.0;

        for (var layer = 0; layer < layers; layer++)
        {
            for (var i = 0; i < gradW[layer].Length; i++)
            {
                gradW[layer][i] = gradW[layer][i] / totalWeight + l2 * network.Weights[layer][i];
                squares += network.Weights[layer][i] * network.Weights[layer][i];
            }

            for (var i = 0; i < gradB[layer].Length; i++)
                gradB[layer][i] /= totalWeight;
        }

        return loss + 0.5 * l2 * squares;
    }
}
