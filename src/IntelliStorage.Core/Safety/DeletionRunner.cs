using IntelliStorage.Core.IO;

namespace IntelliStorage.Core.Safety;

public enum DeletionStatus
{
    /// <summary>Moved to the Recycle Bin.</summary>
    Deleted,

    /// <summary>Refused: the path is in a protected location.</summary>
    Protected,

    /// <summary>Already gone — deleted elsewhere, or moved since the scan.</summary>
    Missing,

    /// <summary>Another program is holding the file open.</summary>
    InUse,

    /// <summary>Attempted and refused by the file system.</summary>
    Failed,
}

/// <param name="Detail">Why, for everything other than <see cref="DeletionStatus.Deleted"/>.</param>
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

    /// <summary>One line for the status bar: what happened, without hiding the parts that did not work.</summary>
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

/// <summary>
/// Carries out a deletion the user has confirmed, one file at a time.
///
/// Three things are deliberately not left to the caller. The protected-location check is repeated here,
/// at the moment of deletion, because the marks were made earlier and the set of protected locations can
/// change in between. A file another program is holding open is skipped rather than fought over. And one
/// file failing never stops the rest: the report says what happened to every path, because the alternative
/// is a user who cannot tell whether their disk was cleaned or half-cleaned.
/// </summary>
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
