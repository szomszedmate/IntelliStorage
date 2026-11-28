using IntelliStorage.Core.Learning;
using IntelliStorage.Core.Models;

namespace IntelliStorage.Core.Recommendations;

/// <summary>
/// What the trained network says about one file, and how that compares to the rule-based recommendation.
///
/// The network is advisory: it never replaces <see cref="RecommendationEngine"/>'s action, because that is
/// what the user marks and deletes from, and a model trained on a few dozen answers has no business
/// deleting files on its own. Its value is in the disagreements — those are the files worth a second look,
/// and the share of them is a number that says something about both the model and the heuristics.
/// </summary>
/// <param name="Score">P(delete) from the model, or null when there is no usable model yet.</param>
public readonly record struct AiOpinion(double? Score)
{
    public bool HasScore => Score is not null;

    /// <summary>On its own the network only answers "would the user delete this?", so it has two verdicts.</summary>
    public RecommendationAction Action =>
        Score is not null && DeletionPredictor.IsDelete(Score.Value)
            ? RecommendationAction.Delete
            : RecommendationAction.Keep;

    /// <summary>
    /// Whether the network wants the file gone and the rules do not, or the other way round.
    /// <see cref="RecommendationAction.Archive"/> and <see cref="RecommendationAction.Review"/> count as
    /// "not gone": a network calling a file deletable where the rules only suggest archiving it is exactly
    /// the kind of difference worth surfacing. Without a score there is nothing to disagree about.
    /// </summary>
    public bool DisagreesWith(RecommendationAction ruleAction) =>
        HasScore && (Action == RecommendationAction.Delete) != (ruleAction == RecommendationAction.Delete);
}
