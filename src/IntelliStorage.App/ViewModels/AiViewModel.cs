using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using IntelliStorage.App.Services;
using IntelliStorage.Core.Analysis;
using IntelliStorage.Core.IO;
using IntelliStorage.Core.Learning;
using IntelliStorage.Core.Models;
using IntelliStorage.Core.Scanning;

namespace IntelliStorage.App.ViewModels;

public partial class AiViewModel : ViewModelBase
{
    private readonly IFolderPickerService _folderPicker;
    private readonly AiSettingsStore _settingsStore;
    private readonly string _defaultDataDirectory;
    private readonly FileSystemScanner _scanner = new();
    private readonly AnalysisEngine _analysisEngine = new();

    private TrainingSession? _session;
    private DeletionPredictor? _predictor;
    private AgreementTracker _agreement = new();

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

    public bool HasCard => CurrentCard is not null;

    // No disk access here: the XAML previewer and tests can create this without side effects.
    // Call Initialize() once the app is really starting.
    public AiViewModel(IFolderPickerService folderPicker)
    {
        _folderPicker = folderPicker;

        var baseDirectory = AppContext.BaseDirectory;
        _settingsStore = new AiSettingsStore(AiLocations.GetSettingsFilePath(baseDirectory));
        _defaultDataDirectory = AiLocations.GetDefaultDataDirectory(baseDirectory);
        _dataDirectory = _defaultDataDirectory;
    }

    public void Initialize()
    {
        DataDirectory = _settingsStore.Load(_defaultDataDirectory).DataDirectory;
        RefreshStorage();

        // Previews left behind by a previous run (e.g. a crash) are not needed any more.
        new PreviewCopier(PreviewDirectory).CleanUp();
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
            _settingsStore.Save(new AiSettings(folder));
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
        IsStorageWritable && !IsPreparing && !HasCard && !string.IsNullOrWhiteSpace(TrainingFolderPath);

    [RelayCommand(CanExecute = nameof(CanStartTraining))]
    private async Task StartTrainingAsync()
    {
        if (string.IsNullOrWhiteSpace(TrainingFolderPath))
            return;

        IsPreparing = true;
        TrainingStatus = "Scanning the folder...";

        try
        {
            var progress = new Progress<ScanProgress>(p => TrainingStatus = $"Scanning the folder... {p.FilesScanned} files");

            var entries = await _scanner.ScanAsync(TrainingFolderPath, progress);
            await RecordScanAsync(entries);
            var facts = _analysisEngine.Analyze(entries).Select(FileFacts.From).ToList();

            var store = new TrainingDataStore(DataDirectory);
            var alreadyLabeled = store.ReadAll()
                .Select(e => e.Facts.Path)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            // The guess is made when a card appears, before the user answers. The delegate looks at the
            // current model each time, so retraining while a session runs takes effect on the next card.
            _session = new TrainingSession(
                new StratifiedSampler(facts, alreadyLabeled),
                store,
                predictor: file => _predictor?.Predict(file, DateTime.UtcNow));
            LastDecisionMessage = string.Empty;
            ShowCurrentFile();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _session = null;
            TrainingStatus = $"Could not prepare the training: {ex.Message}";
        }
        finally
        {
            IsPreparing = false;
        }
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
            LabeledExampleCount = 0;
            StorageMessage = $"Cannot write to this location: {probe.Error}";
            return;
        }

        try
        {
            var examples = new TrainingDataStore(DataDirectory).ReadAll();
            LabeledExampleCount = examples.Count;
            StorageMessage = "Storage is ready.";

            // Agreement is rebuilt from the saved guesses, so it survives restarts.
            _agreement = AgreementTracker.FromExamples(examples);
            UpdateAgreement();
        }
        catch (IOException ex)
        {
            LabeledExampleCount = 0;
            IsStorageWritable = false;
            StorageMessage = $"Cannot read the training data: {ex.Message}";
            return;
        }

        _predictor = DeletionPredictor.TryLoad(ModelPath, out var problem);
        UpdateModelStatus();
        if (_predictor is null && problem is not null && !problem.StartsWith("No trained model"))
            ModelStatus = problem; // e.g. the features changed and the model must be trained again
    }
}
