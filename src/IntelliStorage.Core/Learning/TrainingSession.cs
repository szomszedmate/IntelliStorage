namespace IntelliStorage.Core.Learning;

/// <summary>
/// One training run: offers files one at a time, saves every decision, counts skips.
/// It only records what the user would do. It never touches or deletes any file.
/// </summary>
public sealed class TrainingSession
{
    private readonly StratifiedSampler _sampler;
    private readonly TrainingDataStore _store;
    private readonly Func<DateTime> _utcNow;
    private readonly Func<FileFacts, double?>? _predictor;

    /// <param name="predictor">
    /// The network's P(delete) for a file, or null when there is no model. It is asked when a file is first
    /// offered, i.e. before the user has answered, so the recorded guess is never influenced by the answer.
    /// </param>
    public TrainingSession(
        StratifiedSampler sampler,
        TrainingDataStore store,
        Func<DateTime>? utcNow = null,
        Func<FileFacts, double?>? predictor = null)
    {
        _sampler = sampler;
        _store = store;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _predictor = predictor;
        Advance();
    }

    /// <summary>The file waiting for a decision, or null when the session has run out of files.</summary>
    public SampledFile? Current { get; private set; }

    /// <summary>The network's guess for <see cref="Current"/>, made before the user answered. Null without a model.</summary>
    public double? CurrentPrediction { get; private set; }

    public bool IsFinished => Current is null;

    public int KeptCount { get; private set; }

    public int WouldDeleteCount { get; private set; }

    public int SkippedCount { get; private set; }

    /// <summary>Saves the user's decision for the current file and moves on to the next one.</summary>
    /// <exception cref="IOException">The decision could not be saved. The session stays on the same file.</exception>
    public TrainingExample Decide(bool wouldDelete)
    {
        var current = Current ?? throw new InvalidOperationException("The session has no file to decide on.");

        var example = new TrainingExample(
            _utcNow(),
            current.Facts,
            wouldDelete,
            CurrentPrediction,
            current.Stratum,
            current.SamplingWeight);

        _store.Append(example);

        if (wouldDelete)
            WouldDeleteCount++;
        else
            KeptCount++;

        Advance();
        return example;
    }

    /// <summary>The user does not know. Nothing is saved, so uncertain cases do not become labels.</summary>
    public void Skip()
    {
        if (Current is null)
            throw new InvalidOperationException("The session has no file to skip.");

        SkippedCount++;
        Advance();
    }

    private void Advance()
    {
        Current = _sampler.Next();
        CurrentPrediction = Current is null ? null : _predictor?.Invoke(Current.Facts);
    }
}
