namespace IntelliStorage.App.ViewModels;

public sealed record RecommendationRow(
    string Path,
    long SizeBytes,
    string SizeDisplay,
    string LastAccessDisplay,
    string Category,
    string Action,
    string Reason);
