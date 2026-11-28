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

    /// <summary>Where the editable thresholds are kept between runs. Null until <see cref="Initialize"/>.</summary>
    private AnalysisOptionsStore? _optionsStore;

    /// <summary>Cancels the scan in progress, if there is one.</summary>
    private CancellationTokenSource? _scanCancellation;

    /// <summary>
    /// The last deletion this app carried out, kept so it can be undone: the paths, and the rows they were
    /// shown as, so that putting the files back also puts them back in the grid.
    /// </summary>
    /// <remarks>
    /// Memory only, on purpose. The undo button is for the "that was the wrong button" moment; a deletion
    /// from an earlier session is still in the Recycle Bin and belongs to Explorer, not to a button that
    /// would have to survive a restart to be honest about what it is restoring.
    ///
    /// Paths and rows are kept apart because an AI cleanup run deletes files the grid never listed: those
    /// have a path to put back but no row to put back into it.
    /// </remarks>
    private readonly List<string> _lastDeletionPaths = new();

    private readonly List<RecommendationRow> _lastDeletionRows = new();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AnalyzeCommand))]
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

    /// <summary>How many files the network and the rules reach a different conclusion about.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAiDisagreements))]
    private int _aiDisagreementCount;

    public bool HasAiDisagreements => AiDisagreementCount > 0;

    [ObservableProperty]
    private RecommendationAction? _selectedAction;

    [ObservableProperty]
    private bool _showDeleteConfirmation;

    /// <summary>How many files the user has ticked, across the whole analysis and not just the visible part.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeleteConfirmationMessage))]
    [NotifyPropertyChangedFor(nameof(HasMarkedRows))]
    [NotifyCanExecuteChangedFor(nameof(DeleteSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearMarksCommand))]
    private int _markedCount;

    public bool HasMarkedRows => MarkedCount > 0;

    /// <summary>How many of the listed files sit somewhere the app refuses to delete from.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProtectedRows))]
    private int _protectedCount;

    public bool HasProtectedRows => ProtectedCount > 0;

    public string DeleteConfirmationMessage => $"Are you sure you want to delete {MarkedCount} item(s)?";

    public IEnumerable<RecommendationRow> MarkedRows => _allRows.Where(r => r.IsMarked);

    /// <summary>
    /// The recommendations "Select items" can tick in bulk.
    ///
    /// <see cref="RecommendationAction.Archive"/> is deliberately missing. Ticking is ticking for deletion,
    /// and nothing archives yet, so offering it here would have meant one click to delete exactly the files
    /// the rules said to keep for later — the opposite of the advice next to them. The recommendation itself
    /// stays: it is worth telling the user which large files are worth moving off the disk by hand.
    /// </summary>
    public ObservableCollection<RecommendationAction> Actions { get; } = new(
        Enum.GetValues<RecommendationAction>().Where(action => action != RecommendationAction.Archive));

    /// <summary>True while a scan is running, which is the only time cancelling it means anything.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelScanCommand))]
    private bool _isScanRunning;

    /// <summary>True when the last deletion of this session can still be put back.</summary>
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

    /// <summary>
    /// How sure the network has to be before the unattended cleanup deletes a file. 0 deletes nothing.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AggressivityDescription))]
    [NotifyPropertyChangedFor(nameof(AggressivityDisplay))]
    [NotifyPropertyChangedFor(nameof(AiCleanupConfirmationMessage))]
    private double _aggressivity = CleanupPolicy.Default.Aggressivity;

    private CleanupPolicy CleanupPolicy => new(Aggressivity);

    /// <summary>The dial in words, because "aggressivity: 70" on its own tells the user nothing.</summary>
    public string AggressivityDescription => CleanupPolicy.Describe();

    public string AggressivityDisplay => Aggressivity.ToString("0");

    public string AiCleanupConfirmationMessage =>
        $"Delete everything the network is at least {CleanupPolicy.MinimumConfidence:P0} sure about, " +
        $"in {SelectedFolderPath} and everything under it?";

    [ObservableProperty]
    private bool _showAiCleanupConfirmation;

    /// <summary>True while the cleanup is running, which is the only time stopping it means anything.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelAiCleanupCommand))]
    [NotifyCanExecuteChangedFor(nameof(AiCleanupCommand))]
    [NotifyPropertyChangedFor(nameof(IsWorking))]
    private bool _isCleanupRunning;

    /// <summary>Progress of the run, on a line of its own: for minutes at a time it is the only sign of life.</summary>
    [ObservableProperty]
    private string _cleanupProgress = string.Empty;

    private CancellationTokenSource? _cleanupCancellation;

    /// <summary>Busy with anything, which is what the progress bar should follow.</summary>
    public bool IsWorking => IsBusy || IsCleanupRunning;

    // ----- the analysis rules, editable because they are judgement calls and not findings -----

    /// <summary>Size from which a file counts as large, in megabytes.</summary>
    [ObservableProperty]
    private decimal _largeFileThresholdMb = 500;

    /// <summary>Days without being opened after which a file counts as stale.</summary>
    [ObservableProperty]
    private decimal _staleFileThresholdDays = 180;

    /// <summary>The temp and cache path fragments, one per line, as the text box shows them.</summary>
    [ObservableProperty]
    private string _tempPathFragments = string.Empty;

    /// <summary>Set while the saved settings are being loaded, so loading them does not save them back.</summary>
    private bool _isLoadingOptions;

    partial void OnLargeFileThresholdMbChanged(decimal value) => SaveOptions();

    partial void OnStaleFileThresholdDaysChanged(decimal value) => SaveOptions();

    partial void OnTempPathFragmentsChanged(string value) => SaveOptions();

    /// <summary>Filters <see cref="Results"/> down to the rows whose file name contains it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFiltered))]
    private string? _searchText;

    public bool IsFiltered => !string.IsNullOrWhiteSpace(SearchText);

    /// <summary>Every row of the last analysis, including the ones the search box currently hides.</summary>
    private readonly List<RecommendationRow> _allRows = new();

    /// <summary>
    /// The rows the grid shows: the last analysis as narrowed down by the search box.
    /// </summary>
    /// <remarks>
    /// Replaced wholesale on every filter change rather than cleared and refilled. Refilling raises one
    /// collection-changed event per row, which a scan of tens of thousands of files turns into a visible
    /// stutter on each keystroke; swapping the collection is a single notification.
    /// </remarks>
    [ObservableProperty]
    private ObservableCollection<RecommendationRow> _results = new();

    partial void OnSearchTextChanged(string? value) => ApplyFilter();

    private void ApplyFilter() => Results = new ObservableCollection<RecommendationRow>(_allRows.Where(Matches));

    private bool Matches(RecommendationRow row) =>
        string.IsNullOrWhiteSpace(SearchText) ||
        row.FileName.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The marks live on the rows, so they survive sorting and searching. The count is kept here because the
    /// toolbar and the confirmation need it, and because a row hidden by the search box still counts.
    /// </summary>
    /// <remarks>
    /// Counted by increment, not by re-counting the list: marking a whole category can touch thousands of
    /// rows, and a re-count per row would make that quadratic. The event only fires on a real change, so the
    /// running total stays exact.
    /// </remarks>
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

        // A new analysis replaces the picture the undo button belongs to: putting rows from an earlier run
        // back into a fresh grid would show files that this analysis never looked at. The files themselves
        // are still in the Recycle Bin, so nothing becomes unrecoverable here.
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
        _scans.PropertyChanged += (_, _) => AnalyzeCommand.NotifyCanExecuteChanged();

        TempPathFragments = FragmentsToText(new AnalysisOptions().KnownTempPathFragments);
    }

    public AiViewModel Ai { get; }

    /// <summary>
    /// Loads the saved settings. Separate from the constructor so that the XAML previewer and the tests can
    /// create the view model without touching the disk.
    /// </summary>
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

    /// <summary>The thresholds as the analysis takes them, built from what is in the boxes right now.</summary>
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

    /// <summary>
    /// The locations deletion is refused for. Built fresh each time, because the AI data directory is part
    /// of it and can be moved while the app runs.
    /// </summary>
    private ProtectedPaths CreateProtectedPaths() =>
        ProtectedPaths.ForThisMachine(AppContext.BaseDirectory, Ai.DataDirectory);

    [RelayCommand]
    private async Task OpenContainingFolderAsync(RecommendationRow row)
    {
        var error = await ExplorerLauncher.ShowFileAsync(row.Path);
        if (error is not null)
            StatusText = $"Could not open folder: {error}";
    }

    /// <summary>
    /// Ticks every visible file the chosen recommendation applies to, on top of whatever is already ticked.
    ///
    /// Deliberately the visible rows only: a search in progress means the user is looking at a subset, and
    /// the confirmation can show a count but not a file list, so marking must not reach behind the filter.
    /// Protected files refuse the mark themselves (see <see cref="RecommendationRow.IsMarked"/>).
    /// </summary>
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

    /// <summary>
    /// Moves the marked files to the Recycle Bin.
    ///
    /// Never <c>File.Delete</c>: the recommendation behind a mark can be wrong, so the deletion has to stay
    /// reversible — from the bin by hand today, and from inside the app once undo is built.
    /// </summary>
    [RelayCommand]
    private async Task ConfirmDeleteAsync()
    {
        ShowDeleteConfirmation = false;

        var paths = MarkedRows.Select(r => r.Path).ToList();
        if (paths.Count == 0)
            return;

        // Built fresh and checked again here, not just when the mark was made: the data directory can be
        // moved on the AI tab mid-session, and a path that became protected since must still be safe.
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

                // Kept out of the Recycle Bin measurement: AiViewModel watches the bin to see which
                // deletions the model had predicted, and these came from that same model. Written before
                // the UI is updated, so a crash in between cannot leave them to be counted as the user's.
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

    /// <summary>
    /// Drops the rows whose files are gone and returns them, so they can be put back if the deletion is
    /// undone. The ones that were skipped stay marked on purpose, so a retry after closing the program that
    /// held a file open does not need the marking done again.
    /// </summary>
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

    /// <summary>
    /// Puts the last deletion back: the files from the Recycle Bin, and the rows into the grid.
    ///
    /// Nothing is overwritten — a file that exists again at the old path is reported and left alone. The
    /// restored paths are also dropped from <see cref="AppDeletionLog"/>: they are not deletions any more,
    /// and leaving them there would exclude them from the model's measurement for good, including the next
    /// time the user deletes them for real.
    /// </summary>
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

            // The network's opinion is advisory: it gets its own columns and never changes the rule-based
            // action that marking and deleting work from. One forward pass per file, so off the UI thread.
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
            // Half an analysis is worse than none: the rows that did make it would look like the whole
            // picture, and the duplicate groups behind them would be incomplete.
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

    /// <summary>
    /// Deletes everything in the selected folder the network is sure enough about, without asking per file.
    /// The most destructive thing in the program, so the confirmation says plainly what it is about to do.
    /// </summary>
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

    /// <summary>
    /// Runs the cleanup in the background: scanning a drive and scoring every file on it takes minutes, and
    /// the window has to stay usable throughout — including the button that stops it.
    /// </summary>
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

                // Kept out of the Recycle Bin measurement: these deletions followed the model's own
                // recommendation, and counting them would let it mark its own homework.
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
