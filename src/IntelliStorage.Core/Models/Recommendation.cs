namespace IntelliStorage.Core.Models;

public sealed record Recommendation(AnalyzedFile File, RecommendationAction Action, string Reason);
