namespace IntelliStorage.Core.Learning;

/// <summary>The weights of a network as plain arrays, used for saving and loading.</summary>
public sealed record NetworkSnapshot(int[] LayerSizes, double[][] Weights, double[][] Biases);

/// <summary>
/// A small fully connected network: input -> hidden layers (ReLU) -> one sigmoid output = P(delete).
/// Written by hand on purpose: no native dependencies, deterministic for a given seed, easy to test.
/// Weights of layer l are stored row-major: weights[l][out * inSize + in].
/// </summary>
public sealed class NeuralNetwork
{
    private readonly int[] _sizes;

    public NeuralNetwork(int inputSize, IReadOnlyList<int> hiddenSizes, int seed)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(inputSize);
        if (hiddenSizes.Any(size => size <= 0))
            throw new ArgumentOutOfRangeException(nameof(hiddenSizes), "Every hidden layer needs at least one unit.");

        _sizes = new[] { inputSize }.Concat(hiddenSizes).Append(1).ToArray();
        Weights = new double[_sizes.Length - 1][];
        Biases = new double[_sizes.Length - 1][];

        var random = new Random(seed);
        for (var layer = 0; layer < Weights.Length; layer++)
        {
            var fanIn = _sizes[layer];
            var fanOut = _sizes[layer + 1];
            var scale = Math.Sqrt(2.0 / fanIn); // He initialisation, suited to ReLU

            Weights[layer] = new double[fanOut * fanIn];
            for (var i = 0; i < Weights[layer].Length; i++)
                Weights[layer][i] = NextGaussian(random) * scale;

            Biases[layer] = new double[fanOut];
        }
    }

    private NeuralNetwork(int[] sizes, double[][] weights, double[][] biases)
    {
        _sizes = sizes;
        Weights = weights;
        Biases = biases;
    }

    public int InputSize => _sizes[0];

    public IReadOnlyList<int> LayerSizes => _sizes;

    internal double[][] Weights { get; }

    internal double[][] Biases { get; }

    /// <summary>P(the user would delete this file), between 0 and 1.</summary>
    public double Predict(IReadOnlyList<double> input)
    {
        var activations = Forward(input.ToArray());
        return activations[^1][0];
    }

    public double Predict(float[] input) => Predict(input.Select(v => (double)v).ToArray());

    public NetworkSnapshot ToSnapshot() => new(
        _sizes.ToArray(),
        Weights.Select(w => w.ToArray()).ToArray(),
        Biases.Select(b => b.ToArray()).ToArray());

    /// <exception cref="InvalidDataException">The snapshot is inconsistent (wrong sizes or non-finite numbers).</exception>
    public static NeuralNetwork FromSnapshot(NetworkSnapshot snapshot)
    {
        var sizes = snapshot.LayerSizes;
        if (sizes is null || sizes.Length < 2 || sizes.Any(s => s <= 0) || sizes[^1] != 1)
            throw new InvalidDataException("The network layout is invalid.");

        var layers = sizes.Length - 1;
        if (snapshot.Weights?.Length != layers || snapshot.Biases?.Length != layers)
            throw new InvalidDataException("The number of layers does not match the weights.");

        for (var layer = 0; layer < layers; layer++)
        {
            if (snapshot.Weights[layer]?.Length != sizes[layer] * sizes[layer + 1] ||
                snapshot.Biases[layer]?.Length != sizes[layer + 1])
                throw new InvalidDataException($"Layer {layer} has the wrong number of weights.");

            if (snapshot.Weights[layer].Any(v => !double.IsFinite(v)) || snapshot.Biases[layer].Any(v => !double.IsFinite(v)))
                throw new InvalidDataException($"Layer {layer} contains invalid numbers.");
        }

        return new NeuralNetwork(
            sizes.ToArray(),
            snapshot.Weights.Select(w => w.ToArray()).ToArray(),
            snapshot.Biases.Select(b => b.ToArray()).ToArray());
    }

    /// <summary>Returns the activations of every layer (index 0 is the input itself).</summary>
    internal double[][] Forward(double[] input)
    {
        if (input.Length != InputSize)
            throw new ArgumentException($"Expected {InputSize} inputs but got {input.Length}.", nameof(input));

        var activations = new double[_sizes.Length][];
        activations[0] = input;

        var lastLayer = Weights.Length - 1;
        for (var layer = 0; layer <= lastLayer; layer++)
        {
            var inSize = _sizes[layer];
            var outSize = _sizes[layer + 1];
            var weights = Weights[layer];
            var previous = activations[layer];
            var current = new double[outSize];

            for (var o = 0; o < outSize; o++)
            {
                var sum = Biases[layer][o];
                var offset = o * inSize;
                for (var i = 0; i < inSize; i++)
                    sum += weights[offset + i] * previous[i];

                current[o] = layer == lastLayer ? Sigmoid(sum) : Math.Max(0, sum);
            }

            activations[layer + 1] = current;
        }

        return activations;
    }

    internal static double Sigmoid(double x)
    {
        if (x >= 0)
            return 1.0 / (1.0 + Math.Exp(-x));

        var e = Math.Exp(x);
        return e / (1.0 + e);
    }

    private static double NextGaussian(Random random)
    {
        // Box-Muller transform
        var u1 = 1.0 - random.NextDouble();
        var u2 = random.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
    }
}
