using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IntelliStorage.App.Services;
using IntelliStorage.Core.Analysis;
using IntelliStorage.Core.Duplicates;
using IntelliStorage.Core.Formatting;
using IntelliStorage.Core.IO;
using IntelliStorage.Core.Learning;
using IntelliStorage.Core.Models;
using IntelliStorage.Core.Recommendations;
using IntelliStorage.Core.RecycleBin;
using IntelliStorage.Core.Safety;
using IntelliStorage.Core.Scanning;

namespace IntelliStorage.App.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private readonly IFolderPickerService _folderPicker;
    private readonly ScanCoordinator _scans;
    private readonly FileSystemScanner _scanner = new();
    private readonly DuplicateFinder _duplicateFinder = new();
    private readonly RecommendationEngine _recommendationEngine = new();

    // Where the editable thresholds are kept between runs. Null until Initialize.
    private AnalysisOptionsStore? _optionsStore;

    // Cancels the scan in progress, if there is one.
    private CancellationTokenSource? _scanCancellation;

    // The last deletion's paths and rows, kept in memory for undo.
    private readonly List<string> _lastDeletionPaths = new();

    private readonly List<RecommendationRow> _lastDeletionRows = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AnalyzeCommand))]
    [NotifyCanExecuteChangedFor(nameof(AiCleanupCommand))]
    private string? _selectedFolderPath;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AnalyzeCommand))]
    [NotifyCanExecuteChangedFor(nameof(AiCleanupCommand))]
    [NotifyPropertyChangedFor(nameof(IsWorking))]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusText = "Select a folder to start the analysis.";

    [ObservableProperty]
    private string _totalScannedSizeDisplay = "-";

    [ObservableProperty]
    private int _totalFilesScanned;

    // How many files the network and the rules reach a different conclusion about.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAiDisagreements))]
    private int _aiDisagreementCount;

    public bool HasAiDisagreements => AiDisagreementCount > 0;

    [ObservableProperty]
    private RecommendationAction? _selectedAction;

    [ObservableProperty]
    private bool _showDeleteConfirmation;

    // How many files the user has ticked, across the whole analysis and not just the visible part.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeleteConfirmationMessage))]
    [NotifyPropertyChangedFor(nameof(HasMarkedRows))]
    [NotifyCanExecuteChangedFor(nameof(DeleteSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearMarksCommand))]
    private int _markedCount;

    public bool HasMarkedRows => MarkedCount > 0;

    // How many of the listed files sit somewhere the app refuses to delete from.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProtectedRows))]
    private int _protectedCount;

    public bool HasProtectedRows => ProtectedCount > 0;

    public string DeleteConfirmationMessage => $"Are you sure you want to delete {MarkedCount} item(s)?";

    public IEnumerable<RecommendationRow> MarkedRows => _allRows.Where(r => r.IsMarked);

    // Recommendations "Select items" can mark; Archive is left out on purpose.
    public ObservableCollection<RecommendationAction> Actions { get; } = new(
        Enum.GetValues<RecommendationAction>().Where(action => action != RecommendationAction.Archive));

    // True while a scan is running, which is the only time cancelling it means anything.
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelScanCommand))]
    private bool _isScanRunning;

    // True when the last deletion of this session can still be put back.
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UndoDeletionCommand))]
    [NotifyPropertyChangedFor(nameof(HasUndoableDeletion))]
    [NotifyPropertyChangedFor(nameof(UndoDeletionTooltip))]
    private int _undoableDeletionCount;

    public bool HasUndoableDeletion => UndoableDeletionCount > 0;

    public string UndoDeletionTooltip => UndoableDeletionCount > 0
        ? $"Puts the {UndoableDeletionCount} file(s) of the last deletion back where they were."
        : "Nothing to put back.";

    // ----- unattended AI cleanup -----

    // How sure the network must be before AI cleanup deletes a file; 0 deletes nothing.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AggressivityDescription))]
    [NotifyPropertyChangedFor(nameof(AggressivityDisplay))]
    [NotifyPropertyChangedFor(nameof(AiCleanupConfirmationMessage))]
    private double _aggressivity = CleanupPolicy.Default.Aggressivity;

    private CleanupPolicy CleanupPolicy => new(Aggressivity);

    // The dial in words, because "aggressivity: 70" on its own tells the user nothing.
    public string AggressivityDescription => CleanupPolicy.Describe();

    public string AggressivityDisplay => Aggressivity.ToString("0");

    public string AiCleanupConfirmationMessage =>
        $"Delete everything the network is at least {CleanupPolicy.MinimumConfidence:P0} sure about, " +
        $"in {SelectedFolderPath} and everything under it?";

    [ObservableProperty]
    private bool _showAiCleanupConfirmation;

    // True while the cleanup is running, which is the only time stopping it means anything.
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelAiCleanupCommand))]
    [NotifyCanExecuteChangedFor(nameof(AiCleanupCommand))]
    [NotifyPropertyChangedFor(nameof(IsWorking))]
    private bool _isCleanupRunning;

    // Progress of the run, on a line of its own: for minutes at a time it is the only sign of life.
    [ObservableProperty]
    private string _cleanupProgress = string.Empty;

    private CancellationTokenSource? _cleanupCancellation;

    // Busy with anything, which is what the progress bar should follow.
    public bool IsWorking => IsBusy || IsCleanupRunning;

    // ----- the analysis rules, editable because they are judgement calls and not findings -----

    // Size from which a file counts as large, in megabytes.
    [ObservableProperty]
    private decimal _largeFileThresholdMb = 500;

    // Days without being opened after which a file counts as stale.
    [ObservableProperty]
    private decimal _staleFileThresholdDays = 180;

    // The temp and cache path fragments, one per line, as the text box shows them.
    [ObservableProperty]
    private string _tempPathFragments = string.Empty;

    // Set while the saved settings are being loaded, so loading them does not save them back.
    private bool _isLoadingOptions;

    partial void OnLargeFileThresholdMbChanged(decimal value) => SaveOptions();

    partial void OnStaleFileThresholdDaysChanged(decimal value) => SaveOptions();

    partial void OnTempPathFragmentsChanged(string value) => SaveOptions();

    // Filters Results down to the rows whose file name contains it.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFiltered))]
    private string? _searchText;

    public bool IsFiltered => !string.IsNullOrWhiteSpace(SearchText);

    // Every row of the last analysis, including the ones the search box currently hides.
    private readonly List<RecommendationRow> _allRows = new();

    // The rows shown in the grid, filtered by the search box.
    [ObservableProperty]
    private ObservableCollection<RecommendationRow> _results = new();

    partial void OnSearchTextChanged(string? value) => ApplyFilter();

    private void ApplyFilter() => Results = new ObservableCollection<RecommendationRow>(_allRows.Where(Matches));

    private bool Matches(RecommendationRow row) =>
        string.IsNullOrWhiteSpace(SearchText) ||
        row.FileName.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase);

    // Keeps the marked count in step with the rows' marks.
    private void OnRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RecommendationRow.IsMarked) && sender is RecommendationRow row)
            MarkedCount += row.IsMarked ? 1 : -1;
    }

    private void ClearRows()
    {
        foreach (var row in _allRows)
            row.PropertyChanged -= OnRowPropertyChanged;

        _allRows.Clear();
        Results = new ObservableCollection<RecommendationRow>();
        MarkedCount = 0;
        ProtectedCount = 0;

        // A new analysis drops the undo state; the files stay in the Recycle Bin.
        _lastDeletionPaths.Clear();
        _lastDeletionRows.Clear();
        UndoableDeletionCount = 0;
    }

    private void AddRow(RecommendationRow row)
    {
        row.PropertyChanged += OnRowPropertyChanged;
        _allRows.Add(row);
    }

    public MainViewModel(IFolderPickerService folderPicker, ScanCoordinator? scans = null)
    {
        _folderPicker = folderPicker;
        _scans = scans ?? new ScanCoordinator();
        Ai = new AiViewModel(folderPicker, _scans);

        // Both tabs scan, only one at a time may, so each tab's buttons have to react to the other's.
        _scans.PropertyChanged += (_, _) =>
        {
            AnalyzeCommand.NotifyCanExecuteChanged();
            AiCleanupCommand.NotifyCanExecuteChanged();
        };

        TempPathFragments = FragmentsToText(new AnalysisOptions().KnownTempPathFragments);
    }

    public AiViewModel Ai { get; }

    // Loads the saved settings; kept out of the constructor so previews and tests skip the disk.
    public void Initialize()
    {
        _optionsStore = new AnalysisOptionsStore(AiLocations.GetAnalysisSettingsFilePath(AppContext.BaseDirectory));

        var options = _optionsStore.Load();

        _isLoadingOptions = true;
        try
        {
            LargeFileThresholdMb = Math.Round(options.LargeFileThresholdBytes / (decimal)(1024 * 1024), 2);
            StaleFileThresholdDays = options.StaleFileThresholdDays;
            TempPathFragments = FragmentsToText(options.KnownTempPathFragments);
        }
        finally
        {
            _isLoadingOptions = false;
        }

        Ai.Initialize();
    }

    // The thresholds as the analysis takes them, built from what is in the boxes right now.
    private AnalysisOptions CurrentAnalysisOptions() => new()
    {
        LargeFileThresholdBytes = (long)Math.Max(1, LargeFileThresholdMb * 1024 * 1024),
        StaleFileThresholdDays = (int)Math.Max(1, StaleFileThresholdDays),
        KnownTempPathFragments = TextToFragments(TempPathFragments),
    };

    private void SaveOptions()
    {
        if (_isLoadingOptions || _optionsStore is null)
            return;

        try
        {
            _optionsStore.Save(CurrentAnalysisOptions());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusText = $"The settings could not be saved: {ex.Message}";
        }
    }

    private static string FragmentsToText(IReadOnlyList<string> fragments) => string.Join("\n", fragments);

    private static IReadOnlyList<string> TextToFragments(string text) => text
        .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .ToList();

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

    // The protected locations, rebuilt each time because the data directory can move.
    private ProtectedPaths CreateProtectedPaths() =>
        ProtectedPaths.ForThisMachine(AppContext.BaseDirectory, Ai.DataDirectory);

    [RelayCommand]
    private async Task OpenContainingFolderAsync(RecommendationRow row)
    {
        var error = await ExplorerLauncher.ShowFileAsync(row.Path);
        if (error is not null)
            StatusText = $"Could not open folder: {error}";
    }

    // Marks every visible, unprotected file with the chosen recommendation.
    [RelayCommand]
    private void MarkSelected()
    {
        if (SelectedAction is null)
        {
            StatusText = "Choose a recommendation first, or tick files one by one.";
            return;
        }

        var before = MarkedCount;

        foreach (var row in Results.Where(r => r.Action == SelectedAction))
            row.IsMarked = true;

        var added = MarkedCount - before;
        var skipped = Results.Count(r => r.Action == SelectedAction && !r.CanBeMarked);

        StatusText = skipped > 0
            ? $"{added} file(s) marked. {skipped} left out: protected location."
            : $"{added} file(s) marked, {MarkedCount} in total.";
    }

    [RelayCommand(CanExecute = nameof(HasMarkedRows))]
    private void ClearMarks()
    {
        foreach (var row in _allRows)
            row.IsMarked = false;

        StatusText = "Marking cleared.";
    }

    [RelayCommand(CanExecute = nameof(HasMarkedRows))]
    private void DeleteSelected()
    {
        ShowDeleteConfirmation = true;
    }

    // Moves the marked files to the Recycle Bin.
    [RelayCommand]
    private async Task ConfirmDeleteAsync()
    {
        ShowDeleteConfirmation = false;

        var paths = MarkedRows.Select(r => r.Path).ToList();
        if (paths.Count == 0)
            return;

        // Re-check protection at deletion time: it may have changed since the files were marked.
        var runner = new DeletionRunner(CreateProtectedPaths(), new WindowsDeletableFileSystem());
        var dataDirectory = Ai.DataDirectory;

        IsBusy = true;
        StatusText = $"Deleting {paths.Count} file(s)...";

        try
        {
            // On an STA thread because the Recycle Bin move is a shell call; see StaThread.
            var report = await StaThread.RunAsync(() =>
            {
                var result = runner.Run(paths);

                // Log the app's own deletions, so the model is not scored against them.
                if (result.DeletedCount > 0)
                    new AppDeletionLog(dataDirectory).Append(result.DeletedPaths, DateTime.UtcNow);

                return result;
            });

            RecordForUndo(report.DeletedPaths, RemoveRows(report.DeletedPaths));
            StatusText = report.Summary();

            var failure = report.Skipped.FirstOrDefault(r => r.Status is DeletionStatus.Failed or DeletionStatus.InUse);
            if (failure is not null)
                StatusText += $" First problem: {Path.GetFileName(failure.Path)} — {failure.Detail}.";
        }
        catch (Exception ex)
        {
            StatusText = $"The deletion could not be carried out: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    // Removes the rows of deleted files and returns them for undo.
    private List<RecommendationRow> RemoveRows(IReadOnlyList<string> paths)
    {
        var removed = new List<RecommendationRow>();
        if (paths.Count == 0)
            return removed;

        var deleted = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);

        foreach (var row in _allRows.Where(r => deleted.Contains(r.Path)).ToList())
        {
            row.IsMarked = false; // keeps MarkedCount honest before the row stops reporting
            row.PropertyChanged -= OnRowPropertyChanged;
            _allRows.Remove(row);
            removed.Add(row);
        }

        ProtectedCount = _allRows.Count(r => !r.CanBeMarked);
        AiDisagreementCount = _allRows.Count(r => r.DisagreesWithRule);
        ApplyFilter();

        return removed;
    }

    private void RecordForUndo(IReadOnlyList<string> paths, List<RecommendationRow>? rows = null)
    {
        _lastDeletionPaths.Clear();
        _lastDeletionPaths.AddRange(paths);

        _lastDeletionRows.Clear();
        if (rows is not null)
            _lastDeletionRows.AddRange(rows);

        UndoableDeletionCount = _lastDeletionPaths.Count;
    }

    // Restores the last deletion: files from the Recycle Bin, rows into the grid.
    [RelayCommand(CanExecute = nameof(HasUndoableDeletion))]
    private async Task UndoDeletionAsync()
    {
        var paths = _lastDeletionPaths.ToList();
        var rows = _lastDeletionRows.ToList();
        if (paths.Count == 0)
            return;

        var dataDirectory = Ai.DataDirectory;

        IsBusy = true;
        StatusText = $"Putting {paths.Count} file(s) back...";

        try
        {
            var report = await Task.Run(() =>
            {
                var result = new RecycleBinRestorer().Restore(paths);

                if (result.RestoredCount > 0)
                    new AppDeletionLog(dataDirectory).Remove(result.RestoredPaths);

                return result;
            });

            var restored = new HashSet<string>(report.RestoredPaths, StringComparer.OrdinalIgnoreCase);

            foreach (var row in rows.Where(r => restored.Contains(r.Path)))
                AddRow(row);

            // Back into the order the analysis produced, rather than at the bottom of the list.
            _allRows.Sort((left, right) => right.SizeBytes.CompareTo(left.SizeBytes));

            // Whatever could not be put back is no longer undoable, so the button goes quiet either way.
            _lastDeletionPaths.Clear();
            _lastDeletionRows.Clear();
            UndoableDeletionCount = 0;

            ProtectedCount = _allRows.Count(r => !r.CanBeMarked);
            AiDisagreementCount = _allRows.Count(r => r.DisagreesWithRule);
            ApplyFilter();

            StatusText = report.Summary();

            var failure = report.Skipped.FirstOrDefault();
            if (failure is not null)
                StatusText += $" First problem: {Path.GetFileName(failure.Path)} — {failure.Detail}.";
        }
        catch (Exception ex)
        {
            StatusText = $"The files could not be put back: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void CancelDelete()
    {
        ShowDeleteConfirmation = false;
    }

    private bool CanAnalyze() => !IsBusy && !_scans.IsScanning && !string.IsNullOrWhiteSpace(SelectedFolderPath);

    [RelayCommand(CanExecute = nameof(CanAnalyze))]
    private async Task AnalyzeAsync()
    {
        if (string.IsNullOrWhiteSpace(SelectedFolderPath))
            return;

        // One scan at a time across both tabs: they share the snapshot and access-history logs.
        using var lease = _scans.TryStart();
        if (lease is null)
        {
            StatusText = "A scan is already running on the AI tab. Wait for it, or stop it there.";
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _scanCancellation = cancellation;
        var token = cancellation.Token;

        IsBusy = true;
        IsScanRunning = true;
        ClearRows();
        StatusText = "Analysis in progress...";

        try
        {
            var protectedPaths = CreateProtectedPaths();

            var progress = new Progress<IntelliStorage.Core.Models.ScanProgress>(
                p => StatusText = $"Files scanned: {p.FilesScanned}");

            var entries = await _scanner.ScanAsync(SelectedFolderPath, progress, token);
            await Ai.RecordScanAsync(entries);

            StatusText = $"Looking for duplicates among {entries.Count} files...";
            var duplicates = await _duplicateFinder.FindAsync(entries, token);

            var analyzed = new AnalysisEngine(CurrentAnalysisOptions()).Analyze(entries, duplicates);
            var recommendations = _recommendationEngine.Recommend(analyzed, duplicates, protectedPaths)
                .OrderByDescending(r => r.File.Entry.SizeBytes)
                .ToList();

            // The network's opinion is advisory and gets its own columns.
            StatusText = "Asking the network...";
            var now = DateTime.UtcNow;
            var aiScores = await Task.Run(() => recommendations
                .Select(r => Ai.Predict(FileFacts.From(r.File), now))
                .ToList(), token);

            // Written down so that a file deleted later can be judged against a guess that provably came first.
            await Ai.RecordSnapshotsAsync(recommendations
                .Select((r, i) => new ScanSnapshot(FileFacts.From(r.File), now, aiScores[i]))
                .ToList());

            long totalSize = 0;
            for (var i = 0; i < recommendations.Count; i++)
            {
                var recommendation = recommendations[i];
                totalSize += recommendation.File.Entry.SizeBytes;
                AddRow(new RecommendationRow(
                    recommendation.File.Entry.FullPath,
                    recommendation.File.Entry.SizeBytes,
                    ByteSizeFormatter.Format(recommendation.File.Entry.SizeBytes),
                    recommendation.File.Entry.LastAccessTimeUtc.ToLocalTime().ToString("yyyy.MM.dd"),
                    recommendation.File.Categories.ToString(),
                    recommendation.Action,
                    recommendation.File.Entry.DownloadSourceUrl,
                    recommendation.Reason,
                    aiScores[i],
                    protectedPaths.ReasonFor(recommendation.File.Entry.FullPath)));
            }

            ApplyFilter();
            ProtectedCount = _allRows.Count(r => !r.CanBeMarked);

            TotalFilesScanned = entries.Count;
            TotalScannedSizeDisplay = ByteSizeFormatter.Format(totalSize);
            AiDisagreementCount = _allRows.Count(r => r.DisagreesWithRule);

            StatusText = Ai.HasModel
                ? $"Done. {entries.Count} files analyzed, the network disagrees with the rules on {AiDisagreementCount}."
                : $"Done. {entries.Count} files analyzed. Train a model on the AI tab to fill the AI columns.";
        }
        catch (OperationCanceledException)
        {
            // Discard a partial analysis: it would look complete but is not.
            ClearRows();
            TotalFilesScanned = 0;
            TotalScannedSizeDisplay = "-";
            AiDisagreementCount = 0;
            StatusText = "Scan stopped. Nothing was changed on the disk.";
        }
        catch (Exception ex)
        {
            StatusText = $"An error occurred during analysis: {ex.Message}";
        }
        finally
        {
            _scanCancellation = null;
            IsScanRunning = false;
            IsBusy = false;
        }
    }

    // Deletes everything the network is sure enough about in the selected folder, after one confirmation.
    private bool CanStartAiCleanup() =>
        !IsBusy && !IsCleanupRunning && !_scans.IsScanning &&
        !string.IsNullOrWhiteSpace(SelectedFolderPath);

    [RelayCommand(CanExecute = nameof(CanStartAiCleanup))]
    private void AiCleanup()
    {
        if (!Ai.HasModel)
        {
            StatusText = "There is no trained model yet, so there is no opinion to act on. Train one on the AI tab first.";
            return;
        }

        if (CleanupPolicy.DeletesNothing)
        {
            StatusText = "Aggressivity is at zero, which deletes nothing. Move it up first.";
            return;
        }

        ShowAiCleanupConfirmation = true;
    }

    [RelayCommand]
    private void CancelAiCleanupConfirmation() => ShowAiCleanupConfirmation = false;

    // Runs AI cleanup in the background, so the window and its Stop button stay usable.
    [RelayCommand]
    private async Task ConfirmAiCleanupAsync()
    {
        ShowAiCleanupConfirmation = false;

        var folder = SelectedFolderPath;
        if (string.IsNullOrWhiteSpace(folder) || !Ai.HasModel)
            return;

        // One scan at a time across the whole app, the cleanup's own walk included.
        using var lease = _scans.TryStart();
        if (lease is null)
        {
            StatusText = "A scan is already running. Wait for it, or stop it first.";
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _cleanupCancellation = cancellation;

        var policy = CleanupPolicy;
        var protectedPaths = CreateProtectedPaths();
        var options = CurrentAnalysisOptions();
        var dataDirectory = Ai.DataDirectory;

        IsCleanupRunning = true;
        StatusText = $"AI cleanup running on {folder}. {policy.Describe()}";
        CleanupProgress = "Starting...";

        var progress = new Progress<AiCleanupProgress>(p => CleanupProgress = Describe(p));

        try
        {
            // On an STA thread because every deletion is a shell call to the Recycle Bin; see StaThread.
            var report = await StaThread.RunAsync(() =>
            {
                var runner = new AiCleanupRunner(
                    protectedPaths,
                    new WindowsDeletableFileSystem(),
                    Ai.Predict,
                    options);

                var result = runner.Run(folder, policy, progress, cancellation.Token);

                // Log these deletions, so the model is not scored against its own recommendations.
                if (result.DeletedCount > 0)
                    new AppDeletionLog(dataDirectory).Append(result.DeletedPaths, DateTime.UtcNow);

                return result;
            });

            // Undoable as one run, however many files it touched.
            RecordForUndo(report.DeletedPaths, RemoveRows(report.DeletedPaths));

            StatusText = report.Summary();
            CleanupProgress = string.Empty;

            var failure = report.Deletion.Skipped.FirstOrDefault(
                r => r.Status is DeletionStatus.Failed or DeletionStatus.InUse);
            if (failure is not null)
                StatusText += $" First problem: {Path.GetFileName(failure.Path)} — {failure.Detail}.";
        }
        catch (DirectoryNotFoundException)
        {
            StatusText = $"That folder is no longer there: {folder}";
            CleanupProgress = string.Empty;
        }
        catch (Exception ex)
        {
            StatusText = $"The cleanup stopped on an error: {ex.Message}";
            CleanupProgress = string.Empty;
        }
        finally
        {
            _cleanupCancellation = null;
            IsCleanupRunning = false;
        }
    }

    private static string Describe(AiCleanupProgress progress) => progress.Phase switch
    {
        "Scanning" => $"Scanning... {progress.FilesConsidered} files found",
        "Asking the network" => $"Scoring {progress.FilesConsidered} files...",
        _ => $"Deleting {progress.Deleted} of {progress.Marked} marked files ({progress.FilesConsidered} looked at)",
    };

    private bool CanCancelAiCleanup() => IsCleanupRunning;

    [RelayCommand(CanExecute = nameof(CanCancelAiCleanup))]
    private void CancelAiCleanup()
    {
        CleanupProgress = "Stopping...";
        _cleanupCancellation?.Cancel();
    }

    private bool CanCancelScan() => IsScanRunning;

    [RelayCommand(CanExecute = nameof(CanCancelScan))]
    private void CancelScan()
    {
        StatusText = "Stopping the scan...";
        _scanCancellation?.Cancel();
    }
}
