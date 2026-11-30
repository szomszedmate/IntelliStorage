using IntelliStorage.Core.Learning;

namespace IntelliStorage.Core.Safety;

// How sure the network must be before AI cleanup deletes a file.
public sealed record CleanupPolicy(double Aggressivity)
{
    // Cautious by default: three parts in four certain before anything is touched.
    public static CleanupPolicy Default { get; } = new(50);

    public const double MinAggressivity = 0;
    public const double MaxAggressivity = 100;

    // The probability a file has to reach to be deleted. 1.0 is unreachable, so nothing goes.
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

    // What the dial means in words, because "aggressivity: 70" on its own means nothing.
    public string Describe() => DeletesNothing
        ? "Deletes nothing at this setting."
        : $"Deletes files the network is at least {MinimumConfidence:P0} sure about.";
}
