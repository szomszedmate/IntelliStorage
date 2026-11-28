using IntelliStorage.Core.Analysis;
using IntelliStorage.Core.IO;
using IntelliStorage.Core.Learning;
using IntelliStorage.Core.Models;
using IntelliStorage.Core.Scanning;

namespace IntelliStorage.Core.Safety;

/// <param name="Phase">What it is doing, for a status line that would otherwise sit still for minutes.</param>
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

/// <summary>
/// Deletes what the network is sure enough about, across a whole folder or drive, without asking per file.
///
/// This is the most destructive thing in the program, so it is built out of the parts that already refuse
/// to do damage rather than beside them. Every deletion goes through <see cref="DeletionRunner"/>, which
/// means the Recycle Bin and not <c>File.Delete</c>, the protected-location check at the moment of
/// deletion, files another program holds open skipped, and a per-file account of what happened. The walk
/// skips protected trees outright, so a file in them is never even scored.
///
/// Two things it deliberately does not do. It does not touch a file the model has no opinion about — a
/// missing score is not a quiet "keep", it is a reason to leave the file alone. And it does not trust
/// <see cref="CleanupPolicy"/> to have been set sensibly: at aggressivity 0 it deletes nothing, whatever
/// the scores say.
/// </summary>
public sealed class AiCleanupRunner
{
    private readonly ProtectedPaths _protectedPaths;
    private readonly IDeletableFileSystem _fileSystem;
    private readonly Func<FileFacts, DateTime, double?> _predict;
    private readonly AnalysisOptions _analysisOptions;
    private readonly FileSystemScanner _scanner = new();

    /// <param name="predict">
    /// The network's P(delete) for a file, or null when it has no usable opinion. Normally
    /// <see cref="DeletionPredictor.Predict"/>.
    /// </param>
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

    /// <exception cref="DirectoryNotFoundException">The folder is not there.</exception>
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
                    // Protected trees are pruned from the walk: nothing in them can be deleted, so scoring
                    // them would only slow the run down and pad the counts.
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

    /// <summary>
    /// One file at a time through <see cref="DeletionRunner"/>, so that stopping the run leaves a known
    /// state: everything before the stop is in the Recycle Bin and reported, nothing after it was touched.
    /// </summary>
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
