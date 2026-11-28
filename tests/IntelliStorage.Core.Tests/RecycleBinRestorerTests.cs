using System.Buffers.Binary;
using System.Text;
using IntelliStorage.Core.RecycleBin;

namespace IntelliStorage.Core.Tests;

public class RecycleBinRestorerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "intellistorage-restore-" + Guid.NewGuid().ToString("N"));
    private readonly string _bin;
    private readonly string _home;

    public RecycleBinRestorerTests()
    {
        _bin = Path.Combine(_root, "bin");
        _home = Path.Combine(_root, "home");
        Directory.CreateDirectory(_bin);
        Directory.CreateDirectory(_home);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static readonly DateTime Deleted = new(2026, 10, 21, 9, 30, 0, DateTimeKind.Utc);

    /// <summary>Writes the <c>$I</c>/<c>$R</c> pair Windows leaves behind for a recycled file.</summary>
    private string Recycle(string originalPath, string contents, string stem = "ABCDEF", DateTime? deletedAtUtc = null)
    {
        var extension = Path.GetExtension(originalPath);
        var info = new byte[24 + 4 + (originalPath.Length + 1) * 2];

        BinaryPrimitives.WriteInt64LittleEndian(info, 2);
        BinaryPrimitives.WriteInt64LittleEndian(info.AsSpan(8), contents.Length);
        BinaryPrimitives.WriteInt64LittleEndian(info.AsSpan(16), (deletedAtUtc ?? Deleted).ToFileTimeUtc());
        BinaryPrimitives.WriteInt32LittleEndian(info.AsSpan(24), originalPath.Length + 1);
        Encoding.Unicode.GetBytes(originalPath).CopyTo(info.AsSpan(28));

        var infoPath = Path.Combine(_bin, "$I" + stem + extension);
        File.WriteAllBytes(infoPath, info);
        File.WriteAllText(Path.Combine(_bin, "$R" + stem + extension), contents);

        return infoPath;
    }

    private RecycleBinRestorer Restorer() => new(new RecycleBinReader(new[] { _bin }));

    [Fact]
    public void AFileIsPutBackWhereItCameFrom()
    {
        var original = Path.Combine(_home, "notes.txt");
        var infoPath = Recycle(original, "the contents");

        var report = Restorer().Restore(new[] { original });

        Assert.Equal(1, report.RestoredCount);
        Assert.Equal("the contents", File.ReadAllText(original));

        // Both halves are gone from the bin, so it does not keep showing a file that is back.
        Assert.False(File.Exists(infoPath));
        Assert.Empty(Directory.GetFiles(_bin));
    }

    [Fact]
    public void AFolderThatWasRemovedInTheMeantimeIsRecreated()
    {
        var original = Path.Combine(_home, "gone", "deeper", "notes.txt");
        Recycle(original, "x");

        var report = Restorer().Restore(new[] { original });

        Assert.Equal(1, report.RestoredCount);
        Assert.True(File.Exists(original));
    }

    [Fact]
    public void AFileThatExistsAgainIsNeverOverwritten()
    {
        // An undo that replaced newer work would be worse than no undo at all.
        var original = Path.Combine(_home, "notes.txt");
        Recycle(original, "the old contents");
        File.WriteAllText(original, "written since");

        var report = Restorer().Restore(new[] { original });

        Assert.Equal(0, report.RestoredCount);
        Assert.Equal(RestoreStatus.Occupied, report.Skipped.Single().Status);
        Assert.Equal("written since", File.ReadAllText(original));
        Assert.Equal(2, Directory.GetFiles(_bin).Length); // still recoverable by hand
    }

    [Fact]
    public void AFileNoLongerInTheBinIsReportedAndNotInvented()
    {
        var report = Restorer().Restore(new[] { Path.Combine(_home, "emptied.txt") });

        Assert.Equal(RestoreStatus.NotInBin, report.Results.Single().Status);
        Assert.Contains("no longer in the Recycle Bin", report.Summary());
    }

    [Fact]
    public void TheMostRecentCopyIsTheOneAnUndoMeans()
    {
        // The same path can sit in the bin several times over; the newest is the one just deleted.
        var original = Path.Combine(_home, "notes.txt");
        Recycle(original, "older", stem: "OLD", deletedAtUtc: Deleted.AddDays(-5));
        Recycle(original, "newer", stem: "NEW", deletedAtUtc: Deleted);

        var report = Restorer().Restore(new[] { original });

        Assert.Equal(1, report.RestoredCount);
        Assert.Equal("newer", File.ReadAllText(original));
    }

    [Fact]
    public void OneFailureDoesNotStopTheRest()
    {
        var first = Path.Combine(_home, "first.txt");
        var blocked = Path.Combine(_home, "blocked.txt");
        var last = Path.Combine(_home, "last.txt");

        Recycle(first, "1", stem: "AAA");
        Recycle(blocked, "2", stem: "BBB");
        Recycle(last, "3", stem: "CCC");
        File.WriteAllText(blocked, "in the way");

        var report = Restorer().Restore(new[] { first, blocked, last });

        Assert.Equal(2, report.RestoredCount);
        Assert.Equal(new[] { first, last }, report.RestoredPaths);
        Assert.Equal(3, report.Results.Count);
    }

    [Fact]
    public void RestoringNothingIsNotAnError()
    {
        var report = Restorer().Restore(Array.Empty<string>());

        Assert.Equal(0, report.RestoredCount);
        Assert.Equal("Nothing to put back.", report.Summary());
    }
}
