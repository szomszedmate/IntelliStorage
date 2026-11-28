using IntelliStorage.Core.Learning;

namespace IntelliStorage.Core.Safety;

/// <summary>
/// How sure the network has to be before an unattended cleanup deletes a file.
///
/// One dial, because one dial is what anyone will actually set. What it really controls is a probability
/// threshold, and the mapping is deliberately pessimistic: at the top of the scale the threshold is the
/// network's own <see cref="DeletionPredictor.Threshold"/>, the point where it merely leans towards
/// deleting — not something stricter dressed up as maximum. Anything below the top asks for more certainty
/// than the model's own verdict, never less.
/// </summary>
/// <param name="Aggressivity">
/// 0 to 100. 0 deletes nothing at all (an off switch that cannot be misread), 100 deletes everything the
/// model leans towards deleting.
/// </param>
public sealed record CleanupPolicy(double Aggressivity)
{
    /// <summary>Cautious by default: three parts in four certain before anything is touched.</summary>
    public static CleanupPolicy Default { get; } = new(50);

    public const double MinAggressivity = 0;
    public const double MaxAggressivity = 100;

    /// <summary>The probability a file has to reach to be deleted. 1.0 is unreachable, so nothing goes.</summary>
    public double MinimumConfidence
    {
        get
        {
            var scale = Math.Clamp(Aggressivity, MinAggressivity, MaxAggressivity) / MaxAggressivity;

            // 0 -> 1.0 (nothing is ever this certain), 100 -> 0.5 (the model's own threshold).
            return 1.0 - scale * (1.0 - DeletionPredictor.Threshold);
        }
    }

    public bool DeletesNothing => Aggressivity <= MinAggressivity;

    public bool ShouldDelete(double? probability) =>
        !DeletesNothing && probability is { } p && p >= MinimumConfidence;

    /// <summary>What the dial means in words, because "aggressivity: 70" on its own means nothing.</summary>
    public string Describe() => DeletesNothing
        ? "Deletes nothing at this setting."
        : $"Deletes files the network is at least {MinimumConfidence:P0} sure about.";
}
