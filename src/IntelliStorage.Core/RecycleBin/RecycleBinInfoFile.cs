using System.Buffers.Binary;
using System.Text;

namespace IntelliStorage.Core.RecycleBin;

/// <param name="OriginalPath">Where the file lived before it was deleted.</param>
/// <param name="SizeBytes">Its size at that moment.</param>
/// <param name="DeletedAtUtc">When Windows moved it to the Recycle Bin.</param>
public sealed record RecycleBinEntry(string OriginalPath, long SizeBytes, DateTime DeletedAtUtc);

/// <summary>
/// Reads the metadata Windows writes next to every recycled file.
///
/// Deleting a file leaves two files in <c>&lt;drive&gt;\$Recycle.Bin\&lt;SID&gt;\</c>: <c>$R…</c> holds the
/// contents and <c>$I…</c> holds this record. Only the original path, the size and the deletion time are
/// kept — the last access and last write times are gone, which is why a deletion can only be matched to a
/// file the app had already scanned (see <c>ScanSnapshotStore</c>).
///
/// Layout, little-endian throughout:
/// <list type="bullet">
/// <item>0..7 format version: 1 on Vista through 8.0, 2 from 8.1 on.</item>
/// <item>8..15 original size, 16..23 deletion time as a Windows FILETIME.</item>
/// <item>Version 1: a fixed 520-byte UTF-16 path buffer at 24. Version 2: the path length in characters at
/// 24 (including its null terminator), then that many UTF-16 characters.</item>
/// </list>
/// </summary>
public static class RecycleBinInfoFile
{
    private const int HeaderSize = 24;
    private const int LegacyPathBytes = 520;      // 260 characters, the old MAX_PATH
    private const int MaxPathCharacters = 32768;  // refuses an absurd length from a damaged file

    /// <summary>True for the metadata half of a recycled pair, which is the only half worth reading.</summary>
    public static bool IsInfoFileName(string fileName) =>
        fileName.StartsWith("$I", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The name of the half holding the contents, given the name of the metadata half. The two differ by
    /// one character: <c>$I</c> against <c>$R</c>, with the same random stem and extension.
    /// </summary>
    public static string DataFileNameFor(string infoFileName) =>
        IsInfoFileName(infoFileName) ? "$R" + infoFileName[2..] : infoFileName;

    /// <summary>
    /// Returns null for anything unreadable rather than throwing: a half-written, truncated or
    /// unknown-version record must not interrupt the reading of the rest of the bin.
    /// </summary>
    public static RecycleBinEntry? TryParse(ReadOnlySpan<byte> content)
    {
        if (content.Length < HeaderSize)
            return null;

        var version = BinaryPrimitives.ReadInt64LittleEndian(content);
        var sizeBytes = BinaryPrimitives.ReadInt64LittleEndian(content[8..]);
        var fileTime = BinaryPrimitives.ReadInt64LittleEndian(content[16..]);

        if (sizeBytes < 0)
            return null;

        if (!TryReadFileTime(fileTime, out var deletedAtUtc))
            return null;

        var path = version switch
        {
            1 => ReadLegacyPath(content[HeaderSize..]),
            2 => ReadPath(content[HeaderSize..]),
            _ => null,
        };

        return string.IsNullOrEmpty(path) ? null : new RecycleBinEntry(path, sizeBytes, deletedAtUtc);
    }

    public static RecycleBinEntry? TryRead(string infoFilePath)
    {
        try
        {
            return TryParse(File.ReadAllBytes(infoFilePath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null; // still being written, or not ours to read
        }
    }

    private static string? ReadLegacyPath(ReadOnlySpan<byte> rest) =>
        rest.Length < LegacyPathBytes ? null : Decode(rest[..LegacyPathBytes]);

    private static string? ReadPath(ReadOnlySpan<byte> rest)
    {
        if (rest.Length < 4)
            return null;

        var characters = BinaryPrimitives.ReadInt32LittleEndian(rest);
        if (characters is <= 0 or > MaxPathCharacters)
            return null;

        var bytes = characters * 2;
        return rest.Length < 4 + bytes ? null : Decode(rest.Slice(4, bytes));
    }

    /// <summary>The path is stored null-terminated inside a larger buffer, so everything from the null on is padding.</summary>
    private static string Decode(ReadOnlySpan<byte> utf16)
    {
        var text = Encoding.Unicode.GetString(utf16);
        var terminator = text.IndexOf('\0');

        return terminator >= 0 ? text[..terminator] : text;
    }

    private static bool TryReadFileTime(long fileTime, out DateTime utc)
    {
        utc = default;

        if (fileTime <= 0)
            return false;

        try
        {
            utc = DateTime.FromFileTimeUtc(fileTime);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }
}
