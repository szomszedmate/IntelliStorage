using IntelliStorage.Core.Models;

namespace IntelliStorage.Core.Learning;

/// <summary>
/// The raw facts about a file that the network's features are derived from.
/// Stored as-is (not as a ready-made feature vector) so features can change later without invalidating old labels.
/// </summary>
public sealed record FileFacts(
    string Path,
    long SizeBytes,
    DateTime LastAccessTimeUtc,
    DateTime LastWriteTimeUtc,
    string Extension,
    ScanCategory Categories,
    bool HasDownloadSource)
{
    public static FileFacts From(AnalyzedFile file) => new(
        file.Entry.FullPath,
        file.Entry.SizeBytes,
        file.Entry.LastAccessTimeUtc,
        file.Entry.LastWriteTimeUtc,
        file.Entry.Extension,
        file.Categories,
        file.Entry.DownloadSourceUrl is not null);
}
