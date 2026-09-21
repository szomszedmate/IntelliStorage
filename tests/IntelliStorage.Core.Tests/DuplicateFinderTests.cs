using IntelliStorage.Core.Duplicates;
using IntelliStorage.Core.Scanning;

namespace IntelliStorage.Core.Tests;

public class DuplicateFinderTests
{
    [Fact]
    public async Task FindAsync_GroupsFilesWithIdenticalContent()
    {
        var root = Directory.CreateTempSubdirectory("szakdoga-dup-test-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root.FullName, "a.txt"), "same content");
            await File.WriteAllTextAsync(Path.Combine(root.FullName, "b.txt"), "same content");
            await File.WriteAllTextAsync(Path.Combine(root.FullName, "c.txt"), "different content");

            var scanner = new FileSystemScanner();
            var entries = await scanner.ScanAsync(root.FullName);

            var finder = new DuplicateFinder();
            var groups = await finder.FindAsync(entries);

            var group = Assert.Single(groups);
            Assert.Equal(2, group.Files.Count);
            Assert.Contains(group.Files, f => f.FullPath.EndsWith("a.txt"));
            Assert.Contains(group.Files, f => f.FullPath.EndsWith("b.txt"));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task FindAsync_IgnoresFilesWithSameSizeButDifferentContent()
    {
        var root = Directory.CreateTempSubdirectory("szakdoga-dup-test-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root.FullName, "a.txt"), "aaaaa");
            await File.WriteAllTextAsync(Path.Combine(root.FullName, "b.txt"), "bbbbb");

            var scanner = new FileSystemScanner();
            var entries = await scanner.ScanAsync(root.FullName);

            var finder = new DuplicateFinder();
            var groups = await finder.FindAsync(entries);

            Assert.Empty(groups);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task FindAsync_ReturnsNoGroupsWhenNoDuplicatesExist()
    {
        var root = Directory.CreateTempSubdirectory("szakdoga-dup-test-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root.FullName, "a.txt"), "unique a");

            var scanner = new FileSystemScanner();
            var entries = await scanner.ScanAsync(root.FullName);

            var finder = new DuplicateFinder();
            var groups = await finder.FindAsync(entries);

            Assert.Empty(groups);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task FindAsync_GroupsFilesLargerThanThePartialHashWindow()
    {
        var root = Directory.CreateTempSubdirectory("szakdoga-dup-test-");
        try
        {
            var payload = new byte[100 * 1024];
            new Random(42).NextBytes(payload);

            await File.WriteAllBytesAsync(Path.Combine(root.FullName, "a.bin"), payload);
            await File.WriteAllBytesAsync(Path.Combine(root.FullName, "b.bin"), payload);

            var scanner = new FileSystemScanner();
            var entries = await scanner.ScanAsync(root.FullName);

            var finder = new DuplicateFinder();
            var groups = await finder.FindAsync(entries);

            var group = Assert.Single(groups);
            Assert.Equal(2, group.Files.Count);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task FindAsync_SkipsOfflineFilesWithoutHashingThem()
    {
        var root = Directory.CreateTempSubdirectory("szakdoga-dup-test-");
        try
        {
            var offlinePath = Path.Combine(root.FullName, "cloud-only.txt");
            await File.WriteAllTextAsync(offlinePath, "same content");
            await File.WriteAllTextAsync(Path.Combine(root.FullName, "local.txt"), "same content");
            File.SetAttributes(offlinePath, File.GetAttributes(offlinePath) | FileAttributes.Offline);

            var scanner = new FileSystemScanner();
            var entries = await scanner.ScanAsync(root.FullName);

            var finder = new DuplicateFinder();
            var groups = await finder.FindAsync(entries);

            Assert.Empty(groups);
        }
        finally
        {
            File.SetAttributes(Path.Combine(root.FullName, "cloud-only.txt"), FileAttributes.Normal);
            root.Delete(recursive: true);
        }
    }
}
