using IntelliStorage.Core.Models;

namespace IntelliStorage.Core.Learning;

// The raw facts about a file that the features are computed from.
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
