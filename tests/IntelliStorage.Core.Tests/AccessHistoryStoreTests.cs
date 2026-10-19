using IntelliStorage.Core.Learning;
using IntelliStorage.Core.Models;
using IntelliStorage.Core.Scanning;

namespace IntelliStorage.Core.Tests;

public class AccessHistoryStoreTests
{
    private static readonly DateTime Scan1 = new(2026, 10, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Scan2 = Scan1.AddDays(7);
    private static readonly DateTime Scan3 = Scan1.AddDays(14);
    private static readonly DateTime Accessed = new(2026, 9, 1, 8, 0, 0, DateTimeKind.Utc);

    private static FileEntry Entry(string path, DateTime accessed) =>
        new(path, 100, accessed, accessed, Path.GetExtension(path));

    private static (AccessHistoryStore store, DirectoryInfo dir) Create()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-history-test-");
        return (new AccessHistoryStore(dir.FullName), dir);
    }

    [Fact]
    public void FirstScan_IsOnlyABaseline_NoAccessEvents()
    {
        var (store, dir) = Create();
        try
        {
            var result = store.RecordScan(new[] { Entry(@"C:\a.txt", Accessed), Entry(@"C:\b.txt", Accessed) }, Scan1);

            Assert.Equal(new RecordScanResult(NewFiles: 2, AccessEvents: 0, Unchanged: 0), result);

            var history = store.Load()[@"C:\a.txt"];
            Assert.Equal(0, history.AccessEvents);
            Assert.Equal(Scan1, history.FirstSeenUtc);
            Assert.Equal(Accessed, history.LastAccessTimeUtc);
            Assert.Null(history.LastEventSeenUtc);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void UnchangedFiles_WriteNothingAtAll()
    {
        var (store, dir) = Create();
        try
        {
            var files = new[] { Entry(@"C:\a.txt", Accessed) };
            store.RecordScan(files, Scan1);
            var sizeAfterFirst = new FileInfo(store.FilePath).Length;

            var second = store.RecordScan(files, Scan2);

            Assert.Equal(new RecordScanResult(0, 0, 1), second);
            Assert.Equal(sizeAfterFirst, new FileInfo(store.FilePath).Length);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void AnAccessTimeThatMovedForward_IsCountedOncePerScan()
    {
        var (store, dir) = Create();
        try
        {
            store.RecordScan(new[] { Entry(@"C:\a.txt", Accessed) }, Scan1);

            var second = store.RecordScan(new[] { Entry(@"C:\a.txt", Accessed.AddDays(10)) }, Scan2);
            var third = store.RecordScan(new[] { Entry(@"C:\a.txt", Accessed.AddDays(30)) }, Scan3);

            Assert.Equal(1, second.AccessEvents);
            Assert.Equal(1, third.AccessEvents);

            var history = store.Load()[@"C:\a.txt"];
            Assert.Equal(2, history.AccessEvents);
            Assert.Equal(Scan3, history.LastEventSeenUtc);
            Assert.Equal(Accessed.AddDays(30), history.LastAccessTimeUtc);
            Assert.Equal(Scan1, history.FirstSeenUtc);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void AnAccessTimeThatMovedBackwards_IsFollowedButNotCountedAsAnAccess()
    {
        var (store, dir) = Create();
        try
        {
            store.RecordScan(new[] { Entry(@"C:\a.txt", Accessed.AddDays(20)) }, Scan1);

            var reset = store.RecordScan(new[] { Entry(@"C:\a.txt", Accessed) }, Scan2);
            Assert.Equal(0, reset.AccessEvents);
            Assert.Equal(0, store.Load()[@"C:\a.txt"].AccessEvents);

            // Because the reset was followed, a later real access is still noticed.
            var later = store.RecordScan(new[] { Entry(@"C:\a.txt", Accessed.AddDays(5)) }, Scan3);
            Assert.Equal(1, later.AccessEvents);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void PathsAreComparedCaseInsensitively_LikeWindows()
    {
        var (store, dir) = Create();
        try
        {
            store.RecordScan(new[] { Entry(@"C:\Docs\A.txt", Accessed) }, Scan1);

            var second = store.RecordScan(new[] { Entry(@"c:\docs\a.TXT", Accessed.AddDays(1)) }, Scan2);

            Assert.Equal(new RecordScanResult(0, 1, 0), second);
            Assert.Single(store.Load());
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void HistorySurvivesANewStoreInstance_AndKeepsAccentedPaths()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-history-test-");
        try
        {
            var path = @"C:\Dokumentumok\Beadandó árvíztűrő tükörfúrógép.pdf";
            new AccessHistoryStore(dir.FullName).RecordScan(new[] { Entry(path, Accessed) }, Scan1);
            new AccessHistoryStore(dir.FullName).RecordScan(new[] { Entry(path, Accessed.AddDays(3)) }, Scan2);

            var loaded = new AccessHistoryStore(dir.FullName).Load();

            Assert.Equal(1, loaded[path].AccessEvents);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void DamagedAndTruncatedLines_AreSkipped_AndDoNotGlueOntoTheNextRecord()
    {
        var (store, dir) = Create();
        try
        {
            store.RecordScan(new[] { Entry(@"C:\good1.txt", Accessed) }, Scan1);
            File.AppendAllText(store.FilePath, "this is not a record\n");
            File.AppendAllText(store.FilePath, "123\tnot-a-number\tC:\\x.txt\n");
            File.AppendAllText(store.FilePath, "639000000000000000\t6390000000000"); // interrupted write, no newline

            store.RecordScan(new[] { Entry(@"C:\good2.txt", Accessed) }, Scan2);

            var loaded = store.Load();
            Assert.Contains(@"C:\good1.txt", loaded.Keys);
            Assert.Contains(@"C:\good2.txt", loaded.Keys);
            Assert.Equal(2, loaded.Count);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void LoadOnAnEmptyStore_ReturnsNothing()
    {
        var (store, dir) = Create();
        try
        {
            Assert.Empty(store.Load());
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task RescanningRealFiles_WithoutAnyoneOpeningThem_ShowsNoAccessEvents()
    {
        // The whole point of AccessTimeSafeReader: our own scan (reading Zone.Identifier) must not
        // look like the user opening the files.
        var root = Directory.CreateTempSubdirectory("intellistorage-history-files-");
        var data = Directory.CreateTempSubdirectory("intellistorage-history-data-");
        try
        {
            var downloaded = Path.Combine(root.FullName, "downloaded.zip");
            var plain = Path.Combine(root.FullName, "plain.txt");
            File.WriteAllText(downloaded, "content");
            File.WriteAllText(downloaded + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=https://example.com/d.zip\r\n");
            File.WriteAllText(plain, "content");
            File.SetLastAccessTimeUtc(downloaded, Accessed);
            File.SetLastAccessTimeUtc(plain, Accessed);

            var store = new AccessHistoryStore(data.FullName);
            var scanner = new FileSystemScanner();

            store.RecordScan(await scanner.ScanAsync(root.FullName), Scan1);
            var second = store.RecordScan(await scanner.ScanAsync(root.FullName), Scan2);
            var third = store.RecordScan(await scanner.ScanAsync(root.FullName), Scan3);

            Assert.Equal(0, second.AccessEvents);
            Assert.Equal(0, third.AccessEvents);
            Assert.Equal(2, second.Unchanged);
        }
        finally
        {
            root.Delete(recursive: true);
            data.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ARealOpeningBetweenScans_IsNoticed()
    {
        var root = Directory.CreateTempSubdirectory("intellistorage-history-files-");
        var data = Directory.CreateTempSubdirectory("intellistorage-history-data-");
        try
        {
            var path = Path.Combine(root.FullName, "report.txt");
            File.WriteAllText(path, "content");
            File.SetLastAccessTimeUtc(path, Accessed);

            var store = new AccessHistoryStore(data.FullName);
            var scanner = new FileSystemScanner();
            store.RecordScan(await scanner.ScanAsync(root.FullName), Scan1);

            _ = File.ReadAllText(path); // someone opens the file

            var second = store.RecordScan(await scanner.ScanAsync(root.FullName), Scan2);

            Assert.Equal(1, second.AccessEvents);
            Assert.Equal(1, store.Load()[path].AccessEvents);
        }
        finally
        {
            root.Delete(recursive: true);
            data.Delete(recursive: true);
        }
    }
}
