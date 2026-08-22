using IntelliStorage.Core.Scanning;

namespace IntelliStorage.Core.Tests;

public class FileSystemScannerTests
{
    [Fact]
    public async Task ScanAsync_FindsAllFilesInNestedDirectories()
    {
        var root = Directory.CreateTempSubdirectory("szakdoga-scan-test-");
        try
        {
            var subDir = Directory.CreateDirectory(Path.Combine(root.FullName, "sub"));
            await File.WriteAllTextAsync(Path.Combine(root.FullName, "a.txt"), "hello");
            await File.WriteAllTextAsync(Path.Combine(subDir.FullName, "b.txt"), "world");

            var scanner = new FileSystemScanner();
            var entries = await scanner.ScanAsync(root.FullName);

            Assert.Equal(2, entries.Count);
            Assert.Contains(entries, e => e.FullPath.EndsWith("a.txt"));
            Assert.Contains(entries, e => e.FullPath.EndsWith("b.txt"));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ScanAsync_ThrowsWhenRootDoesNotExist()
    {
        var scanner = new FileSystemScanner();
        var missingPath = Path.Combine(Path.GetTempPath(), "szakdoga-does-not-exist-" + Guid.NewGuid());

        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => scanner.ScanAsync(missingPath));
    }

    [Fact]
    public async Task ScanAsync_ReportsFileSizeCorrectly()
    {
        var root = Directory.CreateTempSubdirectory("szakdoga-scan-test-");
        try
        {
            var filePath = Path.Combine(root.FullName, "sized.bin");
            await File.WriteAllBytesAsync(filePath, new byte[1234]);

            var scanner = new FileSystemScanner();
            var entries = await scanner.ScanAsync(root.FullName);

            var entry = Assert.Single(entries);
            Assert.Equal(1234, entry.SizeBytes);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
