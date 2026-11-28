namespace IntelliStorage.Core.Scanning;

/// <summary>
/// How much of a tree to walk, and what to leave out of it.
/// </summary>
/// <param name="MaxFiles">
/// Stop once this many files have been collected, or null to walk the whole tree. A whole drive takes
/// minutes to enumerate and the training side does not need all of it — a few thousand files is more than
/// anyone will label.
/// </param>
/// <param name="Seed">
/// Seed for the random walk order, for a repeatable sample. Null picks one, so two scans of the same folder
/// see different files.
/// </param>
/// <param name="SkipDirectory">
/// Asked about every directory before it is walked into; true skips it and everything under it. That is
/// the point of filtering here rather than afterwards: a filter applied to the results would already have
/// paid for the walk, and with <paramref name="MaxFiles"/> it would also have spent the budget on files
/// that then get thrown away.
/// </param>
/// <param name="SkipFile">
/// Asked about every file before it is collected; true leaves it out. Separate from
/// <paramref name="SkipDirectory"/> because the two questions genuinely differ — a folder sitting in the
/// system drive's root is fine to walk into even though a file sitting there is not.
/// </param>
public sealed record ScanOptions(
    int? MaxFiles = null,
    int? Seed = null,
    Func<string, bool>? SkipDirectory = null,
    Func<string, bool>? SkipFile = null)
{
    public static ScanOptions Everything { get; } = new();

    /// <summary>A capped scan walks the tree in random order; an uncapped one has no reason to.</summary>
    public bool IsSampled => MaxFiles is > 0;
}
