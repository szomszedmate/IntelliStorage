using System.Buffers.Binary;
using System.Text;
using IntelliStorage.Core.RecycleBin;

namespace IntelliStorage.Core.Tests;

public class RecycleBinInfoFileTests
{
    private static readonly DateTime Deleted = new(2026, 10, 21, 9, 30, 0, DateTimeKind.Utc);

    /// <summary>Builds a <c>$I</c> record the way Windows 8.1 and later write it.</summary>
    private static byte[] Version2(string path, long size, DateTime deletedAtUtc)
    {
        var characters = path.Length + 1; // the stored length counts the null terminator
        var bytes = new byte[24 + 4 + characters * 2];

        BinaryPrimitives.WriteInt64LittleEndian(bytes, 2);
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(8), size);
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(16), deletedAtUtc.ToFileTimeUtc());
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(24), characters);
        Encoding.Unicode.GetBytes(path).CopyTo(bytes.AsSpan(28));

        return bytes;
    }

    /// <summary>Builds the older Vista-through-8.0 record, with its fixed 520-byte path buffer.</summary>
    private static byte[] Version1(string path, long size, DateTime deletedAtUtc)
    {
        var bytes = new byte[24 + 520];

        BinaryPrimitives.WriteInt64LittleEndian(bytes, 1);
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(8), size);
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(16), deletedAtUtc.ToFileTimeUtc());
        Encoding.Unicode.GetBytes(path).CopyTo(bytes.AsSpan(24));

        return bytes;
    }

    [Fact]
    public void ReadsTheCurrentFormat()
    {
        var entry = RecycleBinInfoFile.TryParse(
            Version2(@"D:\Projects\report.docx", 123_456, Deleted));

        Assert.NotNull(entry);
        Assert.Equal(@"D:\Projects\report.docx", entry.OriginalPath);
        Assert.Equal(123_456, entry.SizeBytes);
        Assert.Equal(Deleted, entry.DeletedAtUtc);
    }

    [Fact]
    public void ReadsTheOlderFormat_StoppingAtTheNullTerminator()
    {
        var entry = RecycleBinInfoFile.TryParse(
            Version1(@"C:\Users\test\old.txt", 42, Deleted));

        Assert.NotNull(entry);
        Assert.Equal(@"C:\Users\test\old.txt", entry.OriginalPath);
        Assert.Equal(42, entry.SizeBytes);
    }

    [Fact]
    public void ReadsNonAsciiPaths()
    {
        // The path is UTF-16, so accented folder names have to survive the round trip.
        var path = @"D:\Letöltések\szakdolgozat_végleges.pdf";

        var entry = RecycleBinInfoFile.TryParse(Version2(path, 1, Deleted));

        Assert.NotNull(entry);
        Assert.Equal(path, entry.OriginalPath);
    }

    [Fact]
    public void AnEmptyFileIsNotAnEntry()
    {
        Assert.Null(RecycleBinInfoFile.TryParse(Array.Empty<byte>()));
    }

    [Fact]
    public void ATruncatedRecordIsRefusedInsteadOfGuessed()
    {
        var full = Version2(@"D:\a\b.txt", 10, Deleted);

        // Every prefix shorter than the whole record is unusable, and none of them may throw.
        for (var length = 0; length < full.Length; length++)
            Assert.Null(RecycleBinInfoFile.TryParse(full.AsSpan(0, length)));
    }

    [Fact]
    public void AnUnknownVersionIsRefused()
    {
        var bytes = Version2(@"D:\a\b.txt", 10, Deleted);
        BinaryPrimitives.WriteInt64LittleEndian(bytes, 99);

        Assert.Null(RecycleBinInfoFile.TryParse(bytes));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    public void AnImpossiblePathLengthIsRefused(int characters)
    {
        var bytes = Version2(@"D:\a\b.txt", 10, Deleted);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(24), characters);

        Assert.Null(RecycleBinInfoFile.TryParse(bytes));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-5L)]
    [InlineData(long.MaxValue)]
    public void AnImpossibleDeletionTimeIsRefused(long fileTime)
    {
        var bytes = Version2(@"D:\a\b.txt", 10, Deleted);
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(16), fileTime);

        Assert.Null(RecycleBinInfoFile.TryParse(bytes));
    }

    [Fact]
    public void ANegativeSizeIsRefused()
    {
        var bytes = Version2(@"D:\a\b.txt", 10, Deleted);
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(8), -1);

        Assert.Null(RecycleBinInfoFile.TryParse(bytes));
    }

    [Theory]
    [InlineData("$IABC123.txt", true)]
    [InlineData("$iabc123.txt", true)]
    [InlineData("$RABC123.txt", false)]
    [InlineData("desktop.ini", false)]
    public void OnlyTheMetadataHalfOfARecycledPairIsRecognised(string fileName, bool expected)
    {
        Assert.Equal(expected, RecycleBinInfoFile.IsInfoFileName(fileName));
    }

    [Fact]
    public void ReadAll_PicksUpTheInfoFilesAndIgnoresEverythingElse()
    {
        var dir = Directory.CreateTempSubdirectory("intellistorage-bin-test-");
        try
        {
            File.WriteAllBytes(Path.Combine(dir.FullName, "$IAAAAAA.docx"), Version2(@"D:\one.docx", 11, Deleted));
            File.WriteAllBytes(Path.Combine(dir.FullName, "$IBBBBBB.zip"), Version1(@"D:\two.zip", 22, Deleted));
            File.WriteAllBytes(Path.Combine(dir.FullName, "$RAAAAAA.docx"), new byte[] { 1, 2, 3 });
            File.WriteAllText(Path.Combine(dir.FullName, "desktop.ini"), "[.ShellClassInfo]");
            File.WriteAllBytes(Path.Combine(dir.FullName, "$ICORRUPT.txt"), new byte[] { 0, 0 });

            var entries = new RecycleBinReader(new[] { dir.FullName }).ReadAll();

            Assert.Equal(
                new[] { @"D:\one.docx", @"D:\two.zip" },
                entries.Select(e => e.OriginalPath).OrderBy(p => p));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void ReadAll_IsEmptyForAFolderThatIsNotThere()
    {
        var missing = Path.Combine(Path.GetTempPath(), "intellistorage-no-such-bin-" + Guid.NewGuid());

        Assert.Empty(new RecycleBinReader(new[] { missing }).ReadAll());
    }
}
