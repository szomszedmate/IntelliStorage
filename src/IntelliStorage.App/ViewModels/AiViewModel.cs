using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IntelliStorage.App.Services;
using IntelliStorage.Core.Analysis;
using IntelliStorage.Core.IO;
using IntelliStorage.Core.Learning;
using IntelliStorage.Core.Models;
using IntelliStorage.Core.RecycleBin;
using IntelliStorage.Core.Safety;
using IntelliStorage.Core.Scanning;

namespace IntelliStorage.App.ViewModels;

public partial class AiViewModel : ViewModelBase
{
    private readonly IFolderPickerService _folderPicker;
    private readonly ScanCoordinator _scans;
    private readonly AiSettingsStore _settingsStore;
    private readonly string _defaultDataDirectory;
    private readonly FileSystemScanner _scanner = new();
    private readonly AnalysisEngine _analysisEngine = new();

    /// <summary>Cancels the training scan in progress, if there is one.</summary>
    private CancellationTokenSource? _scanCancellation;

    private TrainingSession? _session;
    private DeletionPredictor? _predictor;
    private AgreementTracker _agreement = new();

    // Mirrors the training store, so the neighbourhood features can be refitted without re-reading the disk.
    private IReadOnlyList<TrainingExample> _examples = Array.Empty<TrainingExample>();

    private DispatcherTimer? _recycleBinTimer;
    private bool _isCheckingRecycleBin;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartTrainingCommand))]
    private string _dataDirectory = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartTrainingCommand))]
    [NotifyCanExecuteChangedFor(nameof(TrainModelCommand))]
    private bool _isStorageWritable;

    [ObservableProperty]
    private string _modelStatus = "No trained model yet.";

    [ObservableProperty]
    private string _modelSummary = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TrainModelCommand))]
    private bool _isTrainingModel;

    [ObservableProperty]
    private string _lastDecisionMessage = string.Empty;

    [ObservableProperty]
    private string _agreementText = "—";

    [ObservableProperty]
    private double _agreementSweep;

    [ObservableProperty]
    private bool _agreementBeatsBaseline;

    [ObservableProperty]
    private string _agreementDetail = "No answers with a network guess yet.";

    [ObservableProperty]
    private string _storageMessage = "Storage not checked yet.";

    [ObservableProperty]
    private int _labeledExampleCount;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartTrainingCommand))]
    private string? _trainingFolderPath;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartTrainingCommand))]
    private bool _isPreparing;

    /// <summary>True while the training scan is running, which is the only time stopping it means anything.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelScanCommand))]
    private bool _isScanRunning;

    /// <summary>
    /// How many files the training scan collects before it stops.
    ///
    /// Training does not need the whole tree — nobody is going to label more than a few hundred cards — and
    /// walking a whole drive costs minutes before the first card appears. So the scan takes a random walk
    /// and stops at this many files. The analysis tab is unaffected: there you do want everything.
    /// </summary>
    [ObservableProperty]
    private decimal _trainingSampleSize = 3000;

    /// <summary>What the last training scan actually looked at. Its own line, because the card prompt owns the status text.</summary>
    [ObservableProperty]
    private string _samplingSummary = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCard))]
    [NotifyCanExecuteChangedFor(nameof(StartTrainingCommand))]
    [NotifyCanExecuteChangedFor(nameof(ChangeDataDirectoryCommand))]
    private TrainCard? _currentCard;

    [ObservableProperty]
    private string _trainingStatus = "Select a folder, then press Train.";

    [ObservableProperty]
    private string _sessionSummary = string.Empty;

    [ObservableProperty]
    private string _cardMessage = string.Empty;

    [ObservableProperty]
    private string _accessHistorySummary = string.Empty;

    [ObservableProperty]
    private bool _watchRecycleBin = true;

    [ObservableProperty]
    private string _deletionWatchText = "—";

    [ObservableProperty]
    private double _deletionWatchSweep;

    [ObservableProperty]
    private string _deletionWatchDetail = "No deletions of your own observed yet.";

    public bool HasCard => CurrentCard is not null;

    /// <summary>True once a usable model is loaded, so the analysis can show its opinion.</summary>
    public bool HasModel => _predictor is not null;

    /// <summary>
    /// The current model's P(delete) for a file, or null while there is no usable model. Safe to call from a
    /// background thread: it only reads the predictor reference, which is replaced wholesale, never mutated.
    /// </summary>
    public double? Predict(FileFacts facts, DateTime referenceUtc) => _predictor?.Predict(facts, referenceUtc);

    // No disk access here: the XAML previewer and tests can create this without side effects.
    // Call Initialize() once the app is really starting.
    public AiViewModel(IFolderPickerService folderPicker, ScanCoordinator? scans = null)
    {
        _folderPicker = folderPicker;
        _scans = scans ?? new ScanCoordinator();

        // The analysis tab scans too, and only one scan may run at a time.
        _scans.PropertyChanged += (_, _) => StartTrainingCommand.NotifyCanExecuteChanged();

        var baseDirectory = AppContext.BaseDirectory;
        _settingsStore = new AiSettingsStore(AiLocations.GetSettingsFilePath(baseDirectory));
        _defaultDataDirectory = AiLocations.GetDefaultDataDirectory(baseDirectory);
        _dataDirectory = _defaultDataDirectory;
    }

    public void Initialize()
    {
        var settings = _settingsStore.Load(_defaultDataDirectory);
        DataDirectory = settings.DataDirectory;
        WatchRecycleBin = settings.WatchRecycleBin;
        RefreshStorage();

        // Previews left behind by a previous run (e.g. a crash) are not needed any more.
        new PreviewCopier(PreviewDirectory).CleanUp();

        // Polling rather than a FileSystemWatcher: the bin lives on every drive, is hidden and system-owned,
        // and a bulk delete would overflow a watcher's buffer and silently drop events. The folder is small,
        // so a pass costs nothing — and the same code picks up whatever was deleted while the app was closed.
        _recycleBinTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(30) };
        _recycleBinTimer.Tick += async (_, _) => await CheckRecycleBinAsync();
        _recycleBinTimer.Start();

        _ = CheckRecycleBinAsync();
    }

    /// <summary>
    /// Compares what the user has deleted themselves against what the model had predicted beforehand.
    ///
    /// Only files already seen by a scan can be judged, because a recycled file's access and write times are
    /// gone, and only predictions recorded before the deletion count (see <see cref="DeletionMatcher"/>).
    /// Deletions the app carried out itself are excluded (see <see cref="AppDeletionLog"/>) — they followed
    /// the model's own recommendation, so counting them would measure the model against itself.
    /// This measures one direction only: the bin shows deletions, never a decision to keep.
    /// </summary>
    private async Task CheckRecycleBinAsync()
    {
        if (!WatchRecycleBin || !IsStorageWritable || _isCheckingRecycleBin)
            return;

        _isCheckingRecycleBin = true;
        var directory = DataDirectory;

        try
        {
            var accuracy = await Task.Run(() =>
            {
                var outcomeStore = new DeletionOutcomeStore(directory);
                var known = outcomeStore.ReadAll();

                var found = DeletionMatcher.Match(
                    new RecycleBinReader().ReadAll(),
                    new ScanSnapshotStore(directory).Load(),
                    known,
                    new AppDeletionLog(directory).ReadAll());

                if (found.Scored.Count > 0)
                    outcomeStore.Append(found.Scored);

                return DeletionAccuracy.From(known.Concat(found.Scored));
            });

            UpdateDeletionWatch(accuracy);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DeletionWatchDetail = $"The Recycle Bin could not be read: {ex.Message}";
        }
        finally
        {
            _isCheckingRecycleBin = false;
        }
    }

    private void UpdateDeletionWatch(DeletionAccuracy accuracy)
    {
        DeletionWatchText = accuracy.HasEnoughData ? $"{accuracy.PredictedRate:P0}" : "—";

        // A full 360 degrees would draw nothing, so stop just short of it.
        DeletionWatchSweep = accuracy.HasEnoughData ? Math.Clamp(accuracy.PredictedRate, 0, 1) * 359.9 : 0;

        DeletionWatchDetail = accuracy.Count == 0
            ? "No deletions of your own observed yet. Scan a folder, then delete something from it as you normally would."
            : accuracy.HasEnoughData
                ? $"Of the {accuracy.Count} files you deleted yourself, the network had already called {accuracy.Predicted} deletable. " +
                  "Each guess was recorded at a scan that happened before the deletion."
                : $"{accuracy.Count} of the {DeletionAccuracy.MinDeletions} observed deletions needed before a percentage is shown.";
    }

    [RelayCommand]
    private void ToggleRecycleBinWatch()
    {
        try
        {
            _settingsStore.Save(new AiSettings(DataDirectory, WatchRecycleBin));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StorageMessage = $"The setting could not be remembered: {ex.Message}";
        }

        if (WatchRecycleBin)
            _ = CheckRecycleBinAsync();
        else
            UpdateDeletionWatch(new DeletionAccuracy(0, 0));
    }

    /// <summary>
    /// Stores what was known about each scanned file and what the model said about it, so a later deletion
    /// can be checked against a guess that provably came first. Never throws: a failing log must not break a scan.
    /// </summary>
    public async Task RecordSnapshotsAsync(IReadOnlyList<ScanSnapshot> snapshots)
    {
        if (!IsStorageWritable)
            return;

        var directory = DataDirectory;

        try
        {
            await Task.Run(() => new ScanSnapshotStore(directory).RecordScan(snapshots));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AccessHistorySummary = $"Scan snapshot could not be saved: {ex.Message}";
        }
    }

    // A running training session writes to the current store, so the location is locked meanwhile.
    private bool CanChangeDataDirectory() => !HasCard;

    [RelayCommand(CanExecute = nameof(CanChangeDataDirectory))]
    private async Task ChangeDataDirectoryAsync()
    {
        var folder = await _folderPicker.PickFolderAsync();
        if (folder is null)
            return;

        DataDirectory = folder;

        try
        {
            _settingsStore.Save(new AiSettings(folder, WatchRecycleBin));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StorageMessage = $"The location is used now, but it could not be remembered: {ex.Message}";
            IsStorageWritable = false;
            return;
        }

        RefreshStorage();
    }

    /// <summary>
    /// Remembers how the files' access times changed since the previous scan (see <see cref="AccessHistoryStore"/>).
    /// Called after every scan; never throws, because a failing history log must not break a scan.
    /// </summary>
    public async Task RecordScanAsync(IReadOnlyList<FileEntry> entries)
    {
        if (!IsStorageWritable)
            return;

        var directory = DataDirectory;
        var scannedAt = DateTime.UtcNow;

        try
        {
            var result = await Task.Run(() => new AccessHistoryStore(directory).RecordScan(entries, scannedAt));

            AccessHistorySummary =
                $"Access history: {result.NewFiles} new files, {result.AccessEvents} accessed since the previous scan, {result.Unchanged} unchanged.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AccessHistorySummary = $"Access history could not be saved: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task SelectTrainingFolderAsync()
    {
        var folder = await _folderPicker.PickFolderAsync();
        if (folder is not null)
            TrainingFolderPath = folder;
    }

    private bool CanStartTraining() =>
        IsStorageWritable && !IsPreparing && !HasCard && !_scans.IsScanning &&
        !string.IsNullOrWhiteSpace(TrainingFolderPath);

    [RelayCommand(CanExecute = nameof(CanStartTraining))]
    private async Task StartTrainingAsync()
    {
        if (string.IsNullOrWhiteSpace(TrainingFolderPath))
            return;

        // One scan at a time across both tabs: they share the snapshot and access-history logs.
        using var lease = _scans.TryStart();
        if (lease is null)
        {
            TrainingStatus = "An analysis is already running on the other tab. Wait for it, or stop it there.";
            return;
        }

        // The locations deletion is refused for. A card asking about C:\Windows\System32\kernel32.dll or
        // C:\pagefile.sys is a question the app would never act on whatever the answer, so it is not worth
        // anyone's click — and the label would teach the network about files it can never touch.
        var protectedPaths = ProtectedPaths.ForThisMachine(AppContext.BaseDirectory, DataDirectory);

        if (protectedPaths.ReasonFor(TrainingFolderPath) is { } protectedReason)
        {
            TrainingStatus = $"That folder is protected ({protectedReason}), so there is nothing here to judge. Pick a folder with your own files in it.";
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _scanCancellation = cancellation;

        IsPreparing = true;
        IsScanRunning = true;
        SamplingSummary = string.Empty;
        TrainingStatus = "Scanning the folder...";

        try
        {
            var sampleSize = (int)Math.Max(1, TrainingSampleSize);
            var progress = new Progress<ScanProgress>(
                p => TrainingStatus = $"Sampling the folder... {p.FilesScanned} of at most {sampleSize} files");

            var entries = await _scanner.ScanAsync(
                TrainingFolderPath,
                progress,
                cancellation.Token,
                new ScanOptions(
                    MaxFiles: sampleSize,
                    SkipDirectory: path => !protectedPaths.AllowsDirectoryContents(path),
                    SkipFile: path => !protectedPaths.Allows(path)));
            await RecordScanAsync(entries);
            var facts = _analysisEngine.Analyze(entries).Select(FileFacts.From).ToList();

            var store = new TrainingDataStore(DataDirectory);
            var alreadyLabeled = store.ReadAll()
                .Select(e => e.Facts.Path)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            // The guess is made when a card appears, before the user answers. The delegate looks at the
            // current model each time, so retraining while a session runs takes effect on the next card.
            SamplingSummary = entries.Count >= sampleSize
                ? $"Sampled {entries.Count} files from the folder — a random walk, stopped at the limit, so a new scan sees different files. System and program locations were left out."
                : $"Scanned the whole folder: {entries.Count} files, system and program locations left out.";

            _session = new TrainingSession(
                new StratifiedSampler(facts, alreadyLabeled),
                store,
                predictor: file => _predictor?.Predict(file, DateTime.UtcNow));
            LastDecisionMessage = string.Empty;
            ShowCurrentFile();
        }
        catch (OperationCanceledException)
        {
            _session = null;
            TrainingStatus = "Scan stopped. Select a folder, then press Train.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _session = null;
            TrainingStatus = $"Could not prepare the training: {ex.Message}";
        }
        finally
        {
            _scanCancellation = null;
            IsScanRunning = false;
            IsPreparing = false;
        }
    }

    private bool CanCancelScan() => IsScanRunning;

    [RelayCommand(CanExecute = nameof(CanCancelScan))]
    private void CancelScan()
    {
        TrainingStatus = "Stopping the scan...";
        _scanCancellation?.Cancel();
    }

    [RelayCommand]
    private void Keep() => Decide(wouldDelete: false);

    [RelayCommand]
    private void WouldDelete() => Decide(wouldDelete: true);

    [RelayCommand]
    private void Skip()
    {
        _session?.Skip();
        ShowCurrentFile();
    }

    [RelayCommand]
    private void StopTraining()
    {
        TrainingStatus = "Training stopped.";
        EndSession();
    }

    [RelayCommand]
    private async Task OpenCardFolderAsync()
    {
        if (CurrentCard is null)
            return;

        var error = await ExplorerLauncher.ShowFileAsync(CurrentCard.Path);
        CardMessage = error is null ? string.Empty : $"Could not open the folder: {error}";
    }

    [RelayCommand]
    private async Task OpenCardFileAsync()
    {
        if (CurrentCard is null)
            return;

        CardMessage = "Opening a temporary copy, the original stays untouched...";
        var error = await SafeFileOpener.OpenCopyAsync(CurrentCard.Path, new PreviewCopier(PreviewDirectory));
        CardMessage = error ?? "Opened a temporary copy. The original's dates are unchanged.";
    }

    private string PreviewDirectory => Path.Combine(DataDirectory, "previews");

    private void Decide(bool wouldDelete)
    {
        if (_session is null)
            return;

        TrainingExample saved;
        try
        {
            saved = _session.Decide(wouldDelete);
            LabeledExampleCount++;
        }
        catch (IOException ex)
        {
            // The session stays on the same file, so nothing is lost.
            TrainingStatus = $"Could not save the decision, try again: {ex.Message}";
            return;
        }

        // The folder statistics follow the newest answer right away, so judging twenty files in one folder
        // already shifts the guess on the twenty-first. The weights only change on the next training.
        _examples = _examples.Append(saved).ToList();
        _predictor = _predictor?.WithFeatures(FeatureSpaces.Default.Fit(_examples));

        // Only now, after the answer is saved, is the network's guess revealed.
        LastDecisionMessage = DecisionFeedback.Describe(saved);
        _agreement.Add(saved);
        UpdateAgreement();
        UpdateModelStatus();

        ShowCurrentFile();
    }

    private string ModelPath => Path.Combine(DataDirectory, "model.json");

    private bool CanTrainModel() => IsStorageWritable && !IsTrainingModel;

    [RelayCommand(CanExecute = nameof(CanTrainModel))]
    private async Task TrainModelAsync()
    {
        IsTrainingModel = true;
        ModelSummary = "Training the network and estimating how good it is...";

        var directory = DataDirectory;
        var modelPath = ModelPath;

        try
        {
            var result = await Task.Run(() =>
                ModelTrainer.TrainAndSave(new TrainingDataStore(directory).ReadAll(), modelPath, DateTime.UtcNow));

            ModelSummary = result.Message;

            if (result.Succeeded)
            {
                _predictor = result.Predictor;
                UpdateModelStatus();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ModelSummary = $"Training failed: {ex.Message}";
        }
        finally
        {
            IsTrainingModel = false;
        }
    }

    private void UpdateModelStatus()
    {
        if (_predictor is null)
        {
            ModelStatus = "No trained model yet.";
            return;
        }

        var metadata = _predictor.Metadata;
        ModelStatus = $"Model trained {metadata.TrainedAtUtc.ToLocalTime():yyyy.MM.dd HH:mm} on {metadata.ExampleCount} labeled files.";

        var newLabels = LabeledExampleCount - metadata.ExampleCount;
        if (newLabels >= 10)
            ModelStatus += $" {newLabels} newer answers are not in it yet, train again to include them.";
    }

    private void UpdateAgreement()
    {
        var snapshot = _agreement.Snapshot;

        AgreementBeatsBaseline = snapshot.BeatsBaseline;
        AgreementText = snapshot.HasEnoughData ? $"{snapshot.WeightedRate:P0}" : "—";

        // A full 360 degrees would draw nothing, so stop just short of it.
        AgreementSweep = snapshot.HasEnoughData ? Math.Clamp(snapshot.WeightedRate, 0, 1) * 359.9 : 0;

        AgreementDetail = snapshot.Count == 0
            ? "No answers with a network guess yet. Train the model, then keep judging files."
            : snapshot.HasEnoughData
                ? $"{snapshot.Agreed} of your last {snapshot.Count} answers matched the network (the percentage is corrected for how files were sampled). " +
                  $"Always answering the common label would have scored {snapshot.MajorityBaselineRate:P0}."
                : $"{snapshot.Count} of the {AgreementTracker.MinDecisions} answers needed before a percentage is shown.";
    }

    private void ShowCurrentFile()
    {
        if (_session is null)
            return;

        SessionSummary = $"This session: kept {_session.KeptCount} · would delete {_session.WouldDeleteCount} · skipped {_session.SkippedCount}";

        CardMessage = string.Empty;

        if (_session.Current is { } current)
        {
            CurrentCard = TrainCard.From(current.Facts);
            TrainingStatus = "Would you keep this file? Nothing is ever deleted here, your answers only teach the network.";
            return;
        }

        TrainingStatus = "No more unlabeled files in this folder.";
        EndSession();
    }

    private void EndSession()
    {
        _session = null;
        CurrentCard = null;
        CardMessage = string.Empty;
        new PreviewCopier(PreviewDirectory).CleanUp();
    }

    private void RefreshStorage()
    {
        var probe = DataDirectoryProbe.Check(DataDirectory);
        IsStorageWritable = probe.IsWritable;

        if (!probe.IsWritable)
        {
            _examples = Array.Empty<TrainingExample>();
            LabeledExampleCount = 0;
            StorageMessage = $"Cannot write to this location: {probe.Error}";
            return;
        }

        try
        {
            var examples = new TrainingDataStore(DataDirectory).ReadAll();
            _examples = examples;
            LabeledExampleCount = examples.Count;
            StorageMessage = "Storage is ready.";

            // Agreement is rebuilt from the saved guesses, so it survives restarts.
            _agreement = AgreementTracker.FromExamples(examples);
            UpdateAgreement();
        }
        catch (IOException ex)
        {
            _examples = Array.Empty<TrainingExample>();
            LabeledExampleCount = 0;
            IsStorageWritable = false;
            StorageMessage = $"Cannot read the training data: {ex.Message}";
            return;
        }

        _predictor = DeletionPredictor.TryLoad(ModelPath, _examples, out var problem);
        UpdateModelStatus();
        if (_predictor is null && problem is not null && !problem.StartsWith("No trained model"))
            ModelStatus = problem; // e.g. the features changed and the model must be trained again
    }
}
