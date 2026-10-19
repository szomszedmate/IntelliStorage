namespace IntelliStorage.Core.Learning;

/// <param name="Count">Decisions in the window that had a network guess.</param>
/// <param name="Agreed">How many of them matched the user's answer.</param>
/// <param name="WeightedRate">Agreement corrected for the skewed (stratified) sampling, i.e. what it would be on a typical folder.</param>
/// <param name="MajorityBaselineRate">What always answering the more common label would have scored on the same decisions.</param>
public sealed record AgreementSnapshot(int Count, int Agreed, double WeightedRate, double MajorityBaselineRate)
{
    public bool HasEnoughData => Count >= AgreementTracker.MinDecisions;

    /// <summary>Agreement is only meaningful if it is clearly above what a trivial answer would have given.</summary>
    public bool BeatsBaseline => HasEnoughData && WeightedRate >= MajorityBaselineRate + 0.05;
}

/// <summary>
/// How much the user has recently agreed with the network: the share of the last N decisions where the
/// network's guess (made before the user answered) equals the user's answer.
/// Counted from the saved examples, so it survives restarts and keeps following a retrained network.
/// </summary>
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

    /// <summary>Examples without a network guess (made before any model existed) are ignored.</summary>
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

/// <summary>The sentence shown after the user answered, revealing what the network had guessed.</summary>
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
