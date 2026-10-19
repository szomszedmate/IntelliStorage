namespace IntelliStorage.Core.Learning;

/// <summary>One labeled decision by the user: "would I delete this file?".</summary>
/// <param name="CapturedAtUtc">When the decision was made. Time-based features are computed relative to this.</param>
/// <param name="WouldDelete">The label. Nothing is ever deleted — this only records the user's intent.</param>
/// <param name="ModelPrediction">The network's P(delete) before the user answered, or null if there was no model yet.</param>
/// <param name="Stratum">Which sampling stratum the file was drawn from (e.g. "Temp", "Stale", "Other").</param>
/// <param name="SamplingWeight">Natural share of the stratum / its share of the sample, so skewed sampling can be corrected later.</param>
public sealed record TrainingExample(
    DateTime CapturedAtUtc,
    FileFacts Facts,
    bool WouldDelete,
    double? ModelPrediction = null,
    string Stratum = "",
    double SamplingWeight = 1.0,
    int SchemaVersion = TrainingExample.CurrentSchemaVersion)
{
    public const int CurrentSchemaVersion = 1;
}
