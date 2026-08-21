namespace Szakdoga.App.ViewModels;

public sealed record RecommendationRow(
    string Path,
    string SizeDisplay,
    string LastAccessDisplay,
    string Category,
    string Action,
    string Reason);
