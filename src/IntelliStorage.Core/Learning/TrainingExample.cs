namespace IntelliStorage.Core.Learning;

// One labeled decision by the user: would they delete this file?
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
