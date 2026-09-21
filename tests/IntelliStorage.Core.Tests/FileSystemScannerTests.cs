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

    [Fact]
    public async Task ScanAsync_ReadsDownloadSourceUrlFromZoneIdentifier()
    {
        var root = Directory.CreateTempSubdirectory("szakdoga-scan-test-");
        try
        {
            var filePath = Path.Combine(root.FullName, "downloaded.zip");
            await File.WriteAllTextAsync(filePath, "content");
            await File.WriteAllTextAsync(
                filePath + ":Zone.Identifier",
                "[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=https://example.com/downloaded.zip\r\n");

            var scanner = new FileSystemScanner();
            var entries = await scanner.ScanAsync(root.FullName);

            var entry = Assert.Single(entries);
            Assert.Equal("https://example.com/downloaded.zip", entry.DownloadSourceUrl);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ScanAsync_LeavesDownloadSourceUrlNullWithoutZoneIdentifier()
    {
        var root = Directory.CreateTempSubdirectory("szakdoga-scan-test-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root.FullName, "local.txt"), "content");

            var scanner = new FileSystemScanner();
            var entries = await scanner.ScanAsync(root.FullName);

            var entry = Assert.Single(entries);
            Assert.Null(entry.DownloadSourceUrl);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ScanAsync_SkipsZoneIdentifierReadForOfflineFiles()
    {
        var root = Directory.CreateTempSubdirectory("szakdoga-scan-test-");
        try
        {
            var filePath = Path.Combine(root.FullName, "cloud-only.zip");
            await File.WriteAllTextAsync(filePath, "content");
            await File.WriteAllTextAsync(
                filePath + ":Zone.Identifier",
                "[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=https://example.com/cloud-only.zip\r\n");
            File.SetAttributes(filePath, File.GetAttributes(filePath) | FileAttributes.Offline);

            var scanner = new FileSystemScanner();
            var entries = await scanner.ScanAsync(root.FullName);

            var entry = Assert.Single(entries);
            Assert.Null(entry.DownloadSourceUrl);
        }
        finally
        {
            File.SetAttributes(
                Path.Combine(root.FullName, "cloud-only.zip"),
                FileAttributes.Normal);
            root.Delete(recursive: true);
        }
    }
}
