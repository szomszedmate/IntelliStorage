namespace IntelliStorage.Core.Scanning;

// Options for a scan: file cap, seed, and directory and file filters.
public sealed record ScanOptions(
    int? MaxFiles = null,
    int? Seed = null,
    Func<string, bool>? SkipDirectory = null,
    Func<string, bool>? SkipFile = null)
{
    public static ScanOptions Everything { get; } = new();

    // A capped scan walks the tree in random order; an uncapped one has no reason to.
    public bool IsSampled => MaxFiles is > 0;
}
