namespace IntelliStorage.Core.RecycleBin;

/// <param name="InfoFilePath">The <c>$I…</c> half, holding the metadata.</param>
/// <param name="DataFilePath">The <c>$R…</c> half, holding the contents.</param>
public sealed record RecycleBinItem(string InfoFilePath, string DataFilePath, RecycleBinEntry Entry);

public enum RestoreStatus
{
    /// <summary>Moved back to where it was.</summary>
    Restored,

    /// <summary>Not in the Recycle Bin any more — emptied, or restored by hand already.</summary>
    NotInBin,

    /// <summary>A file with that name exists again, so putting this one back would overwrite it.</summary>
    Occupied,

    /// <summary>Attempted and refused by the file system.</summary>
    Failed,
}

/// <param name="Detail">Why, for everything other than <see cref="RestoreStatus.Restored"/>.</param>
public sealed record FileRestoreResult(string Path, RestoreStatus Status, string? Detail = null);

public sealed record RestoreReport(IReadOnlyList<FileRestoreResult> Results)
{
    public IReadOnlyList<string> RestoredPaths { get; } = Results
        .Where(r => r.Status == RestoreStatus.Restored)
        .Select(r => r.Path)
        .ToList();

    public int RestoredCount => RestoredPaths.Count;

    public IReadOnlyList<FileRestoreResult> Skipped { get; } = Results
        .Where(r => r.Status != RestoreStatus.Restored)
        .ToList();

    public string Summary()
    {
        if (Results.Count == 0)
            return "Nothing to put back.";

        var parts = new List<string> { $"{RestoredCount} file(s) put back" };

        foreach (var group in Skipped.GroupBy(r => r.Status))
        {
            parts.Add(group.Key switch
            {
                RestoreStatus.NotInBin => $"{group.Count()} no longer in the Recycle Bin",
                RestoreStatus.Occupied => $"{group.Count()} skipped (a file is there again)",
                _ => $"{group.Count()} failed",
            });
        }

        return string.Join(", ", parts) + ".";
    }
}

/// <summary>
/// Puts recycled files back where they came from.
///
/// A recycled file is just the <c>$R…</c> half of a pair sitting in <c>$Recycle.Bin\&lt;SID&gt;</c>, with
/// the <c>$I…</c> half recording where it came from. Restoring is therefore a move back plus deleting the
/// metadata — the same thing Explorer's "Restore" does, which is why a file put back this way disappears
/// from the bin properly instead of lingering as a half-pair.
///
/// Nothing here overwrites: if a file with that name exists again, the restore is skipped and reported. An
/// undo that silently replaced newer work would be worse than no undo at all.
/// </summary>
public sealed class RecycleBinRestorer
{
    private readonly RecycleBinReader _reader;

    public RecycleBinRestorer(RecycleBinReader? reader = null)
    {
        _reader = reader ?? new RecycleBinReader();
    }

    /// <param name="originalPaths">Where the files lived before they were deleted.</param>
    public RestoreReport Restore(IEnumerable<string> originalPaths)
    {
        var wanted = originalPaths.ToList();
        if (wanted.Count == 0)
            return new RestoreReport(Array.Empty<FileRestoreResult>());

        // The same path can have been deleted more than once; the most recent copy is the one an undo means.
        var newestByPath = _reader.ReadItems()
            .GroupBy(item => item.Entry.OriginalPath, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => group.OrderByDescending(item => item.Entry.DeletedAtUtc).First(),
                StringComparer.OrdinalIgnoreCase);

        return new RestoreReport(wanted.Select(path => RestoreOne(path, newestByPath)).ToList());
    }

    private static FileRestoreResult RestoreOne(string path, Dictionary<string, RecycleBinItem> newestByPath)
    {
        if (!newestByPath.TryGetValue(path, out var item))
            return new FileRestoreResult(path, RestoreStatus.NotInBin, "it is not in the Recycle Bin");

        try
        {
            if (File.Exists(path))
                return new FileRestoreResult(path, RestoreStatus.Occupied, "a file with that name exists again");

            if (!File.Exists(item.DataFilePath))
                return new FileRestoreResult(path, RestoreStatus.NotInBin, "its contents are no longer in the bin");

            // The folder it came from can have been deleted in the meantime.
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            File.Move(item.DataFilePath, path, overwrite: false);

            // Only now: while the metadata is still there, a failed move leaves a restorable pair behind.
            TryDelete(item.InfoFilePath);

            return new FileRestoreResult(path, RestoreStatus.Restored);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new FileRestoreResult(path, RestoreStatus.Failed, ex.Message);
        }
    }

    /// <summary>
    /// A leftover <c>$I</c> file is cosmetic — the bin shows an entry whose contents are gone — and far
    /// less bad than reporting a successful restore as a failure.
    /// </summary>
    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
