using IntelliStorage.Core.Analysis;
using IntelliStorage.Core.IO;
using IntelliStorage.Core.Learning;
using IntelliStorage.Core.Models;
using IntelliStorage.Core.Scanning;

namespace IntelliStorage.Core.Safety;

// Phase: What it is doing, for a status line that would otherwise sit still for minutes.
public sealed record AiCleanupProgress(
    string Phase,
    int FilesConsidered,
    int Marked,
    int Deleted,
    string? CurrentPath = null);

public sealed record AiCleanupReport(
    int FilesConsidered,
    int Marked,
    DeletionReport Deletion,
    bool WasCancelled)
{
    public int DeletedCount => Deletion.DeletedCount;

    public IReadOnlyList<string> DeletedPaths => Deletion.DeletedPaths;

    public string Summary()
    {
        if (FilesConsidered == 0)
            return WasCancelled ? "Stopped before anything was looked at." : "No readable files in that folder.";

        var text = $"Looked at {FilesConsidered} files, the network marked {Marked}. {Deletion.Summary()}";

        return WasCancelled ? "Stopped early. " + text : text;
    }
}

// Deletes everything the network is sure enough about, without asking per file.
public sealed class AiCleanupRunner
{
    private readonly ProtectedPaths _protectedPaths;
    private readonly IDeletableFileSystem _fileSystem;
    private readonly Func<FileFacts, DateTime, double?> _predict;
    private readonly AnalysisOptions _analysisOptions;
    private readonly FileSystemScanner _scanner = new();

    // Creates the runner; the predictor returns null when it has no opinion.
    public AiCleanupRunner(
        ProtectedPaths protectedPaths,
        IDeletableFileSystem fileSystem,
        Func<FileFacts, DateTime, double?> predict,
        AnalysisOptions? analysisOptions = null)
    {
        _protectedPaths = protectedPaths;
        _fileSystem = fileSystem;
        _predict = predict;
        _analysisOptions = analysisOptions ?? new AnalysisOptions();
    }

    // Throws DirectoryNotFoundException when: the folder is not there.
    public AiCleanupReport Run(
        string folder,
        CleanupPolicy policy,
        IProgress<AiCleanupProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (policy.DeletesNothing)
        {
            return new AiCleanupReport(0, 0, new DeletionReport(Array.Empty<FileDeletionResult>()), WasCancelled: false);
        }

        var cancelled = false;
        IReadOnlyList<FileEntry> entries;

        progress?.Report(new AiCleanupProgress("Scanning", 0, 0, 0, folder));

        try
        {
            entries = _scanner
                .ScanAsync(
                    folder,
                    new Progress<ScanProgress>(p => progress?.Report(
                        new AiCleanupProgress("Scanning", p.FilesScanned, 0, 0, p.CurrentDirectory))),
                    cancellationToken,
                    // Skip protected trees: nothing in them can be deleted.
                    new ScanOptions(
                        SkipDirectory: path => !_protectedPaths.AllowsDirectoryContents(path),
                        SkipFile: path => !_protectedPaths.Allows(path)))
                .GetAwaiter()
                .GetResult();
        }
        catch (OperationCanceledException)
        {
            return new AiCleanupReport(0, 0, new DeletionReport(Array.Empty<FileDeletionResult>()), WasCancelled: true);
        }

        progress?.Report(new AiCleanupProgress("Asking the network", entries.Count, 0, 0));

        var now = DateTime.UtcNow;
        var analyzed = new AnalysisEngine(_analysisOptions).Analyze(entries);
        var doomed = new List<string>();

        foreach (var file in analyzed)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                cancelled = true;
                break;
            }

            // No score means no opinion, and no opinion is not permission.
            if (policy.ShouldDelete(_predict(FileFacts.From(file), now)))
                doomed.Add(file.Entry.FullPath);
        }

        progress?.Report(new AiCleanupProgress("Deleting", entries.Count, doomed.Count, 0));

        var deletion = DeleteWithProgress(doomed, entries.Count, progress, cancellationToken, ref cancelled);

        return new AiCleanupReport(entries.Count, doomed.Count, deletion, cancelled);
    }

    // Deletes one file at a time, so stopping leaves a known state.
    private DeletionReport DeleteWithProgress(
        IReadOnlyList<string> paths,
        int considered,
        IProgress<AiCleanupProgress>? progress,
        CancellationToken cancellationToken,
        ref bool cancelled)
    {
        var runner = new DeletionRunner(_protectedPaths, _fileSystem);
        var results = new List<FileDeletionResult>(paths.Count);
        var deleted = 0;

        foreach (var path in paths)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                cancelled = true;
                break;
            }

            var result = runner.Run(new[] { path }).Results[0];
            results.Add(result);

            if (result.Status == DeletionStatus.Deleted)
                deleted++;

            progress?.Report(new AiCleanupProgress("Deleting", considered, paths.Count, deleted, path));
        }

        return new DeletionReport(results);
    }
}
