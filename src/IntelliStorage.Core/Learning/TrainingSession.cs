namespace IntelliStorage.Core.Learning;

// One training run: offers files one by one and saves each decision.
public sealed class TrainingSession
{
    private readonly StratifiedSampler _sampler;
    private readonly TrainingDataStore _store;
    private readonly Func<DateTime> _utcNow;
    private readonly Func<FileFacts, double?>? _predictor;

    // Starts a session; the predictor's guess is recorded before each answer.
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

    // The file waiting for a decision, or null when the session has run out of files.
    public SampledFile? Current { get; private set; }

    // The network's guess for Current, made before the user answered. Null without a model.
    public double? CurrentPrediction { get; private set; }

    public bool IsFinished => Current is null;

    public int KeptCount { get; private set; }

    public int WouldDeleteCount { get; private set; }

    public int SkippedCount { get; private set; }

    // Saves the decision for the current file and moves on.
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

    // The user does not know. Nothing is saved, so uncertain cases do not become labels.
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
