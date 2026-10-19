using System.Text;

namespace IntelliStorage.Core.IO;

/// <summary>Appends text to a line-based log file in a way that survives an earlier interrupted write.</summary>
internal static class AppendOnlyText
{
    private static readonly UTF8Encoding Utf8WithoutBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <param name="text">One or more complete lines, each ending with a newline.</param>
    public static void Append(string path, string text)
    {
        var bytes = Utf8WithoutBom.GetBytes(text);

        using var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);

        // An interrupted earlier write can leave a last line without a newline. Starting a new record
        // right after it would glue the two together and lose the new, valid one as well.
        if (stream.Length > 0)
        {
            stream.Seek(-1, SeekOrigin.End);
            if (stream.ReadByte() != '\n')
                stream.WriteByte((byte)'\n');
        }

        stream.Seek(0, SeekOrigin.End);
        stream.Write(bytes);
    }
}
