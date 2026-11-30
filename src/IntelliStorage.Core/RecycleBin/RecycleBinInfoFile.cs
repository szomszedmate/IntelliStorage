using System.Buffers.Binary;
using System.Text;

namespace IntelliStorage.Core.RecycleBin;

// One Recycle Bin entry: original path, size and deletion time.
public sealed record RecycleBinEntry(string OriginalPath, long SizeBytes, DateTime DeletedAtUtc);

// Parses the $I metadata file Windows writes for every recycled file.
public static class RecycleBinInfoFile
{
    private const int HeaderSize = 24;
    private const int LegacyPathBytes = 520;      // 260 characters, the old MAX_PATH
    private const int MaxPathCharacters = 32768;  // refuses an absurd length from a damaged file

    // True for the metadata half of a recycled pair, which is the only half worth reading.
    public static bool IsInfoFileName(string fileName) =>
        fileName.StartsWith("$I", StringComparison.OrdinalIgnoreCase);

    // The $R file name that holds the contents for a given $I file.
    public static string DataFileNameFor(string infoFileName) =>
        IsInfoFileName(infoFileName) ? "$R" + infoFileName[2..] : infoFileName;

    // Parses an $I record; returns null for anything unreadable.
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

    // The path is stored null-terminated inside a larger buffer, so everything from the null on is padding.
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
