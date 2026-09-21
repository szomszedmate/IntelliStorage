using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IntelliStorage.App.Services;
using IntelliStorage.Core.Analysis;
using IntelliStorage.Core.Duplicates;
using IntelliStorage.Core.Formatting;
using IntelliStorage.Core.Models;
using IntelliStorage.Core.Recommendations;
using IntelliStorage.Core.Scanning;

namespace IntelliStorage.App.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private readonly IFolderPickerService _folderPicker;
    private readonly FileSystemScanner _scanner = new();
    private readonly DuplicateFinder _duplicateFinder = new();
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

    [ObservableProperty]
    private RecommendationAction? _selectedAction;

    [ObservableProperty]
    private bool _showDeleteConfirmation;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeleteConfirmationMessage))]
    private IEnumerable<RecommendationRow> _selectedRows = Array.Empty<RecommendationRow>();

    public string DeleteConfirmationMessage => $"Are you sure you want to delete {SelectedRows.Count()} item(s)?";

    public ObservableCollection<RecommendationAction> Actions { get; } = new(Enum.GetValues<RecommendationAction>());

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

    [RelayCommand]
    private void OpenContainingFolder(RecommendationRow row)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{row.Path}\"",
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            StatusText = $"Could not open folder: {ex.Message}";
        }
    }

    [RelayCommand]
    private void MarkSelected()
    {
        SelectedRows = Results.Where(r => r.Action == SelectedAction).ToList();
    }

    [RelayCommand]
    private void DeleteSelected()
    {
        ShowDeleteConfirmation = true;
    }

    [RelayCommand]
    private void ConfirmDelete()
    {
        foreach (var row in SelectedRows)
        {
            // TODO actually delete the files
        }

        ShowDeleteConfirmation = false;
    }

    // TODO undo deletion

    [RelayCommand]
    private void CancelDelete()
    {
        ShowDeleteConfirmation = false;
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
            var progress = new Progress<IntelliStorage.Core.Models.ScanProgress>(
                p => StatusText = $"Files scanned: {p.FilesScanned}");

            var entries = await _scanner.ScanAsync(SelectedFolderPath, progress);

            StatusText = "Looking for duplicates...";
            var duplicates = await _duplicateFinder.FindAsync(entries);

            var analyzed = _analysisEngine.Analyze(entries, duplicates);
            var recommendations = _recommendationEngine.Recommend(analyzed);

            long totalSize = 0;
            foreach (var recommendation in recommendations.OrderByDescending(r => r.File.Entry.SizeBytes))
            {
                totalSize += recommendation.File.Entry.SizeBytes;
                Results.Add(new RecommendationRow(
                    recommendation.File.Entry.FullPath,
                    recommendation.File.Entry.SizeBytes,
                    ByteSizeFormatter.Format(recommendation.File.Entry.SizeBytes),
                    recommendation.File.Entry.LastAccessTimeUtc.ToLocalTime().ToString("yyyy.MM.dd"),
                    recommendation.File.Categories.ToString(),
                    recommendation.Action,
                    recommendation.File.Entry.DownloadSourceUrl,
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
