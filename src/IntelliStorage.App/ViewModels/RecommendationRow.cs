using CommunityToolkit.Mvvm.ComponentModel;
using IntelliStorage.Core.Models;
using IntelliStorage.Core.Recommendations;

namespace IntelliStorage.App.ViewModels;

/// <param name="action">The rule-based recommendation. This is what marking and deleting act on.</param>
/// <param name="aiScore">The trained network's P(delete), or null when there is no usable model yet.</param>
/// <param name="protectedReason">
/// Why this file may not be deleted, or null when it may. Protected files are still analyzed and listed —
/// a 4 GB installer under Program Files is worth knowing about — only the mark is withheld.
/// </param>
/// <remarks>
/// A class rather than a record because the mark is mutable state the grid binds to, and a record cannot
/// derive from <see cref="ObservableObject"/>.
/// </remarks>
public sealed class RecommendationRow(
    string path,
    long sizeBytes,
    string sizeDisplay,
    string lastAccessDisplay,
    string category,
    RecommendationAction action,
    string? downloadLink,
    string reason,
    double? aiScore = null,
    string? protectedReason = null) : ObservableObject
{
    private bool _isMarked;

    public string Path { get; } = path;

    public long SizeBytes { get; } = sizeBytes;

    public string SizeDisplay { get; } = sizeDisplay;

    public string LastAccessDisplay { get; } = lastAccessDisplay;

    public string Category { get; } = category;

    public RecommendationAction Action { get; } = action;

    public string? DownloadLink { get; } = downloadLink;

    public string Reason { get; } = reason;

    public double? AiScore { get; } = aiScore;

    public string? ProtectedReason { get; } = protectedReason;

    /// <summary>The bare file name, which is what the search box filters on.</summary>
    public string FileName { get; } = System.IO.Path.GetFileName(path);

    public bool CanBeMarked => ProtectedReason is null;

    /// <summary>
    /// Whether the user has picked this file out for deletion.
    ///
    /// The setter coerces rather than trusting its caller: a protected file cannot be marked through the
    /// checkbox, through "Select items", or through anything added later, so the delete path only has to
    /// deal with files that were allowed to be marked in the first place.
    /// </summary>
    public bool IsMarked
    {
        get => _isMarked;
        set => SetProperty(ref _isMarked, value && CanBeMarked);
    }

    /// <summary>What the checkbox's tooltip says; for a protected file, why it is disabled.</summary>
    public string MarkTooltip => ProtectedReason is null
        ? "Tick to pick this file out for deletion."
        : $"Protected: {ProtectedReason}. IntelliStorage never deletes from here.";

    private AiOpinion Opinion => new(AiScore);

    public string AiScoreDisplay => AiScore is null ? "–" : AiScore.Value.ToString("0.00");

    public RecommendationAction AiAction => Opinion.Action;

    public bool DisagreesWithRule => Opinion.DisagreesWith(Action);

    public string AiVerdict => !Opinion.HasScore
        ? string.Empty
        : DisagreesWithRule ? $"{AiAction} ⚠" : AiAction.ToString();
}
