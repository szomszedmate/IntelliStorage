using IntelliStorage.Core.Duplicates;
using IntelliStorage.Core.IO;
using IntelliStorage.Core.Scanning;

namespace IntelliStorage.Core.Tests;

public class AccessTimeSafeReaderTests
{
    private static readonly DateTime OldAccessTimeUtc = new(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private static string CreateFileWithOldAccessTime(DirectoryInfo root, string name, string content, bool withZoneIdentifier = false)
    {
        var path = Path.Combine(root.FullName, name);
        File.WriteAllText(path, content);

        if (withZoneIdentifier)
            File.WriteAllText(path + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=https://example.com/" + name + "\r\n");

        File.SetLastAccessTimeUtc(path, OldAccessTimeUtc);
        return path;
    }

    // Control: proves that on the volume running the tests an ordinary read really does change the
    // access time. If this fails, the other tests in this class would pass vacuously.
    [Fact]
    public void Control_OrdinaryReadChangesAccessTime()
    {
        var root = Directory.CreateTempSubdirectory("intellistorage-atime-test-");
        try
        {
            var path = CreateFileWithOldAccessTime(root, "control.txt", "content");

            _ = File.ReadAllBytes(path);

            Assert.NotEqual(OldAccessTimeUtc, File.GetLastAccessTimeUtc(path));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void Open_ReadingMainStreamKeepsAccessTime()
    {
        var root = Directory.CreateTempSubdirectory("intellistorage-atime-test-");
        try
        {
            var path = CreateFileWithOldAccessTime(root, "data.txt", "hello world");

            using (var reader = AccessTimeSafeReader.Open(path))
            using (var text = new StreamReader(reader.Stream))
            {
                Assert.True(reader.SuppressesAccessTimeUpdate);
                Assert.Equal("hello world", text.ReadToEnd());
            }

            Assert.Equal(OldAccessTimeUtc, File.GetLastAccessTimeUtc(path));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void Open_ReadingAlternateStreamKeepsAccessTime()
    {
        var root = Directory.CreateTempSubdirectory("intellistorage-atime-test-");
        try
        {
            var path = CreateFileWithOldAccessTime(root, "download.zip", "content", withZoneIdentifier: true);

            using (var reader = AccessTimeSafeReader.Open(path, ":Zone.Identifier"))
            using (var text = new StreamReader(reader.Stream))
            {
                Assert.True(reader.SuppressesAccessTimeUpdate);
                Assert.Contains("HostUrl=https://example.com/download.zip", text.ReadToEnd());
            }

            Assert.Equal(OldAccessTimeUtc, File.GetLastAccessTimeUtc(path));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void Dispose_UndoesAChangeMadeByAnotherProgramWhileTheFileWasOpen()
    {
        // Measured on real data: antivirus scans downloaded archives when they are opened, through its
        // own handle, and moves the access time. The suppression on our handle cannot prevent that.
        var root = Directory.CreateTempSubdirectory("intellistorage-atime-test-");
        try
        {
            var path = CreateFileWithOldAccessTime(root, "archive.zip", "content", withZoneIdentifier: true);

            using (var reader = AccessTimeSafeReader.Open(path))
            {
                File.SetLastAccessTimeUtc(path, DateTime.UtcNow); // "someone else" touches it meanwhile
                Assert.NotEqual(OldAccessTimeUtc, File.GetLastAccessTimeUtc(path));
                _ = reader.Stream.ReadByte();
            }

            Assert.Equal(OldAccessTimeUtc, File.GetLastAccessTimeUtc(path));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void Dispose_AlsoRestoresTheMainFileWhenOnlyAnAlternateStreamWasRead()
    {
        var root = Directory.CreateTempSubdirectory("intellistorage-atime-test-");
        try
        {
            var path = CreateFileWithOldAccessTime(root, "download.pdf", "content", withZoneIdentifier: true);

            using (AccessTimeSafeReader.Open(path, ":Zone.Identifier"))
            {
                File.SetLastAccessTimeUtc(path, DateTime.UtcNow);
            }

            Assert.Equal(OldAccessTimeUtc, File.GetLastAccessTimeUtc(path));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void Open_ThrowsFileNotFoundForMissingStream()
    {
        var root = Directory.CreateTempSubdirectory("intellistorage-atime-test-");
        try
        {
            var path = CreateFileWithOldAccessTime(root, "plain.txt", "content");

            Assert.Throws<FileNotFoundException>(() => AccessTimeSafeReader.Open(path, ":Zone.Identifier"));
            Assert.Equal(OldAccessTimeUtc, File.GetLastAccessTimeUtc(path));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Scan_DoesNotChangeAccessTimeOfScannedFiles()
    {
        var root = Directory.CreateTempSubdirectory("intellistorage-atime-test-");
        try
        {
            var downloaded = CreateFileWithOldAccessTime(root, "downloaded.zip", "content", withZoneIdentifier: true);
            var local = CreateFileWithOldAccessTime(root, "local.txt", "content");

            var entries = await new FileSystemScanner().ScanAsync(root.FullName);

            Assert.Equal(2, entries.Count);
            Assert.Equal(OldAccessTimeUtc, File.GetLastAccessTimeUtc(downloaded));
            Assert.Equal(OldAccessTimeUtc, File.GetLastAccessTimeUtc(local));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task DuplicateSearch_DoesNotChangeAccessTimeOfHashedFiles()
    {
        var root = Directory.CreateTempSubdirectory("intellistorage-atime-test-");
        try
        {
            var a = CreateFileWithOldAccessTime(root, "a.txt", "same content");
            var b = CreateFileWithOldAccessTime(root, "b.txt", "same content");

            var entries = await new FileSystemScanner().ScanAsync(root.FullName);
            var groups = await new DuplicateFinder().FindAsync(entries);

            Assert.Single(groups);
            Assert.Equal(OldAccessTimeUtc, File.GetLastAccessTimeUtc(a));
            Assert.Equal(OldAccessTimeUtc, File.GetLastAccessTimeUtc(b));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
