using IntelliStorage.Core.Learning;
using IntelliStorage.Core.Models;

namespace IntelliStorage.Core.Recommendations;

// The network's opinion about a file, compared with the rule-based recommendation.
public readonly record struct AiOpinion(double? Score)
{
    public bool HasScore => Score is not null;

    // On its own the network only answers "would the user delete this?", so it has two verdicts.
    public RecommendationAction Action =>
        Score is not null && DeletionPredictor.IsDelete(Score.Value)
            ? RecommendationAction.Delete
            : RecommendationAction.Keep;

    // True if exactly one of the network and the rules recommends deletion.
    public bool DisagreesWith(RecommendationAction ruleAction) =>
        HasScore && (Action == RecommendationAction.Delete) != (ruleAction == RecommendationAction.Delete);
}
