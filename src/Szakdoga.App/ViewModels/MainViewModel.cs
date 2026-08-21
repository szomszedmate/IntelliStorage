using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Szakdoga.App.Services;
using Szakdoga.Core.Analysis;
using Szakdoga.Core.Formatting;
using Szakdoga.Core.Recommendations;
using Szakdoga.Core.Scanning;

namespace Szakdoga.App.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private readonly IFolderPickerService _folderPicker;
    private readonly FileSystemScanner _scanner = new();
    private readonly AnalysisEngine _analysisEngine = new();
    private readonly RecommendationEngine _recommendationEngine = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AnalyzeCommand))]
    private string? _selectedFolderPath;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AnalyzeCommand))]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusText = "Select a folder to start the analysis.";

    [ObservableProperty]
    private string _totalScannedSizeDisplay = "-";

    [ObservableProperty]
    private int _totalFilesScanned;

    public ObservableCollection<RecommendationRow> Results { get; } = new();

    public MainViewModel(IFolderPickerService folderPicker)
    {
        _folderPicker = folderPicker;
    }

    // Parameterless constructor for the XAML previewer's Design.DataContext.
    public MainViewModel() : this(new NullFolderPickerService())
    {
    }

    private sealed class NullFolderPickerService : IFolderPickerService
    {
        public Task<string?> PickFolderAsync() => Task.FromResult<string?>(null);
    }

    [RelayCommand]
    private async Task BrowseFolderAsync()
    {
        var folder = await _folderPicker.PickFolderAsync();
        if (folder is not null)
            SelectedFolderPath = folder;
    }

    private bool CanAnalyze() => !IsBusy && !string.IsNullOrWhiteSpace(SelectedFolderPath);

    [RelayCommand(CanExecute = nameof(CanAnalyze))]
    private async Task AnalyzeAsync()
    {
        if (string.IsNullOrWhiteSpace(SelectedFolderPath))
            return;

        IsBusy = true;
        Results.Clear();
        StatusText = "Analysis in progress...";

        try
        {
            var progress = new Progress<Szakdoga.Core.Models.ScanProgress>(
                p => StatusText = $"Files scanned: {p.FilesScanned}");

            var entries = await _scanner.ScanAsync(SelectedFolderPath, progress);
            var analyzed = _analysisEngine.Analyze(entries);
            var recommendations = _recommendationEngine.Recommend(analyzed);

            long totalSize = 0;
            foreach (var recommendation in recommendations.OrderByDescending(r => r.File.Entry.SizeBytes))
            {
                totalSize += recommendation.File.Entry.SizeBytes;
                Results.Add(new RecommendationRow(
                    recommendation.File.Entry.FullPath,
                    ByteSizeFormatter.Format(recommendation.File.Entry.SizeBytes),
                    recommendation.File.Entry.LastAccessTimeUtc.ToLocalTime().ToString("yyyy.MM.dd"),
                    recommendation.File.Categories.ToString(),
                    recommendation.Action.ToString(),
                    recommendation.Reason));
            }

            TotalFilesScanned = entries.Count;
            TotalScannedSizeDisplay = ByteSizeFormatter.Format(totalSize);
            StatusText = $"Done. {entries.Count} files analyzed.";
        }
        catch (Exception ex)
        {
            StatusText = $"An error occurred during analysis: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
