namespace IntelliStorage.Core.Learning;

// Recent agreement between the network and the user, with its majority baseline.
public sealed record AgreementSnapshot(int Count, int Agreed, double WeightedRate, double MajorityBaselineRate)
{
    public bool HasEnoughData => Count >= AgreementTracker.MinDecisions;

    // Agreement is only meaningful if it is clearly above what a trivial answer would have given.
    public bool BeatsBaseline => HasEnoughData && WeightedRate >= MajorityBaselineRate + 0.05;
}

// Tracks how often the network's guess matched the user's last N answers.
public sealed class AgreementTracker
{
    public const int DefaultWindow = 50;
    public const int MinDecisions = 10;

    private readonly int _windowSize;
    private readonly Queue<Decision> _window = new();

    private readonly record struct Decision(bool Agreed, bool WouldDelete, double Weight);

    public AgreementTracker(int windowSize = DefaultWindow)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(windowSize);
        _windowSize = windowSize;
    }

    // Examples without a network guess (made before any model existed) are ignored.
    public void Add(TrainingExample example)
    {
        if (example.ModelPrediction is not { } prediction)
            return;

        var weight = double.IsFinite(example.SamplingWeight) && example.SamplingWeight > 0 ? example.SamplingWeight : 1.0;
        _window.Enqueue(new Decision(DeletionPredictor.IsDelete(prediction) == example.WouldDelete, example.WouldDelete, weight));

        while (_window.Count > _windowSize)
            _window.Dequeue();
    }

    public AgreementSnapshot Snapshot
    {
        get
        {
            if (_window.Count == 0)
                return new AgreementSnapshot(0, 0, 0, 0);

            var total = _window.Sum(d => d.Weight);
            var agreed = _window.Where(d => d.Agreed).Sum(d => d.Weight);
            var deleteWeight = _window.Where(d => d.WouldDelete).Sum(d => d.Weight);

            return new AgreementSnapshot(
                _window.Count,
                _window.Count(d => d.Agreed),
                agreed / total,
                Math.Max(deleteWeight, total - deleteWeight) / total);
        }
    }

    public static AgreementTracker FromExamples(IEnumerable<TrainingExample> examples, int windowSize = DefaultWindow)
    {
        var tracker = new AgreementTracker(windowSize);
        foreach (var example in examples)
            tracker.Add(example);

        return tracker;
    }
}

// The sentence shown after the user answered, revealing what the network had guessed.
public static class DecisionFeedback
{
    public static string Describe(TrainingExample example)
    {
        if (example.ModelPrediction is not { } prediction)
            return "Saved. There was no trained network yet, so it had no guess.";

        var guessed = DeletionPredictor.IsDelete(prediction);
        var agreed = guessed == example.WouldDelete;

        return $"The network guessed: {Label(guessed)}. You said: {Label(example.WouldDelete)}. {(agreed ? "✓ Agreed" : "✗ Disagreed")}";
    }

    private static string Label(bool wouldDelete) => wouldDelete ? "would delete" : "keep";
}
