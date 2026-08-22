namespace IntelliStorage.Core.Models;

public sealed record DuplicateGroup(string Hash, IReadOnlyList<FileEntry> Files);
