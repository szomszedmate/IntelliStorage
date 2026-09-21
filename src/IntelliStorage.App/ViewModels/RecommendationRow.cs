using IntelliStorage.Core.Models;

namespace IntelliStorage.App.ViewModels;

public sealed record RecommendationRow(
    string Path,
    long SizeBytes,
    string SizeDisplay,
    string LastAccessDisplay,
    string Category,
    RecommendationAction Action,
    string? DownloadLink,
    string Reason);
