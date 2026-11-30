using IntelliStorage.Core.IO;

namespace IntelliStorage.Core.Safety;

public enum DeletionStatus
{
    // Moved to the Recycle Bin.
    Deleted,

    // Refused: the path is in a protected location.
    Protected,

    // Already gone — deleted elsewhere, or moved since the scan.
    Missing,

    // Another program is holding the file open.
    InUse,

    // Attempted and refused by the file system.
    Failed,
}

// Detail: Why, for everything other than DeletionStatus.Deleted.
public sealed record FileDeletionResult(string Path, DeletionStatus Status, string? Detail = null);

public sealed record DeletionReport(IReadOnlyList<FileDeletionResult> Results)
{
    public IReadOnlyList<string> DeletedPaths { get; } = Results
        .Where(r => r.Status == DeletionStatus.Deleted)
        .Select(r => r.Path)
        .ToList();

    public int DeletedCount => DeletedPaths.Count;

    public IReadOnlyList<FileDeletionResult> Skipped { get; } = Results
        .Where(r => r.Status != DeletionStatus.Deleted)
        .ToList();

    // One line for the status bar: what happened, without hiding the parts that did not work.
    public string Summary()
    {
        if (Results.Count == 0)
            return "Nothing to delete.";

        var parts = new List<string> { $"{DeletedCount} file(s) moved to the Recycle Bin" };

        foreach (var group in Skipped.GroupBy(r => r.Status))
        {
            parts.Add(group.Key switch
            {
                DeletionStatus.Protected => $"{group.Count()} left alone (protected location)",
                DeletionStatus.Missing => $"{group.Count()} already gone",
                DeletionStatus.InUse => $"{group.Count()} in use by another program",
                _ => $"{group.Count()} failed",
            });
        }

        return string.Join(", ", parts) + ".";
    }
}

// Carries out a confirmed deletion file by file, with a per-file report.
public sealed class DeletionRunner
{
    private readonly ProtectedPaths _protectedPaths;
    private readonly IDeletableFileSystem _fileSystem;

    public DeletionRunner(ProtectedPaths protectedPaths, IDeletableFileSystem fileSystem)
    {
        _protectedPaths = protectedPaths;
        _fileSystem = fileSystem;
    }

    public DeletionReport Run(IEnumerable<string> paths, CancellationToken cancellationToken = default)
    {
        var results = new List<FileDeletionResult>();

        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            results.Add(DeleteOne(path));
        }

        return new DeletionReport(results);
    }

    private FileDeletionResult DeleteOne(string path)
    {
        var protectedReason = _protectedPaths.ReasonFor(path);
        if (protectedReason is not null)
            return new FileDeletionResult(path, DeletionStatus.Protected, protectedReason);

        try
        {
            if (!_fileSystem.Exists(path))
                return new FileDeletionResult(path, DeletionStatus.Missing, "the file is no longer there");

            if (_fileSystem.IsInUse(path))
                return new FileDeletionResult(path, DeletionStatus.InUse, "another program has it open");

            _fileSystem.SendToRecycleBin(path);
            return new FileDeletionResult(path, DeletionStatus.Deleted);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return new FileDeletionResult(path, DeletionStatus.Failed, ex.Message);
        }
    }
}
