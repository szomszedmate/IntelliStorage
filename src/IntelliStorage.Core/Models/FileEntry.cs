namespace IntelliStorage.Core.Models;

public sealed record FileEntry(
    string FullPath,
    long SizeBytes,
    DateTime LastAccessTimeUtc,
    DateTime LastWriteTimeUtc,
    string Extension,
    string? DownloadSourceUrl = null);
