using CommunityToolkit.Mvvm.ComponentModel;
using IntelliStorage.Core.Models;
using IntelliStorage.Core.Recommendations;

namespace IntelliStorage.App.ViewModels;

// One row of the results grid: a file, its recommendation and the network's score.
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

    // The bare file name, which is what the search box filters on.
    public string FileName { get; } = System.IO.Path.GetFileName(path);

    public bool CanBeMarked => ProtectedReason is null;

    // Whether the file is marked for deletion; protected files can never be marked.
    public bool IsMarked
    {
        get => _isMarked;
        set => SetProperty(ref _isMarked, value && CanBeMarked);
    }

    // What the checkbox's tooltip says; for a protected file, why it is disabled.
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
