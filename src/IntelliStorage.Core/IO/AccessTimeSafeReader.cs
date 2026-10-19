using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace IntelliStorage.Core.IO;

/// <summary>
/// Opens a file (or one of its NTFS alternate data streams) for reading without changing the
/// file's last-access time, so scanning does not make files look recently used.
///
/// Two layers of protection:
/// 1. On NTFS, calling SetFileTime on an open handle with -1 for the last-access time tells the file system
///    not to update that time for operations done through OUR handle.
/// 2. Other programs can still touch the time while we have the file open. Measured: antivirus scans
///    downloaded archives and documents when they are opened, through its own handle. So when the reader is
///    disposed, the access time is compared with the original and put back if it changed.
/// The fallback for layer 1 (no permission for it, long paths, non-Windows) is layer 2 alone.
/// </summary>
public sealed class AccessTimeSafeReader : IDisposable
{
    private const uint GenericRead = 0x80000000;
    private const uint FileWriteAttributes = 0x100;
    private const uint ShareAll = 0x1 | 0x2 | 0x4; // read | write | delete
    private const uint OpenExisting = 3;
    private const uint FileAttributeNormal = 0x80;
    private const int ErrorFileNotFound = 2;

    private readonly string _filePath;
    private readonly DateTime _originalAccessTimeUtc;

    private AccessTimeSafeReader(FileStream stream, bool suppressesAccessTimeUpdate, string filePath, DateTime originalAccessTimeUtc)
    {
        Stream = stream;
        SuppressesAccessTimeUpdate = suppressesAccessTimeUpdate;
        _filePath = filePath;
        _originalAccessTimeUtc = originalAccessTimeUtc;
    }

    public FileStream Stream { get; }

    /// <summary>
    /// True when the file system itself is told not to touch the access time through this reader's handle;
    /// false when only the restore-on-dispose layer protects the file.
    /// </summary>
    public bool SuppressesAccessTimeUpdate { get; }

    /// <param name="filePath">The file whose access time must stay unchanged.</param>
    /// <param name="streamSuffix">Optional stream to read instead of the main data, e.g. ":Zone.Identifier".</param>
    /// <exception cref="FileNotFoundException">The file or the requested stream does not exist.</exception>
    public static AccessTimeSafeReader Open(string filePath, string streamSuffix = "")
    {
        var fullPath = filePath + streamSuffix;
        var original = File.GetLastAccessTimeUtc(filePath); // metadata only, does not touch the time

        if (OperatingSystem.IsWindows() && TryOpenWithoutAccessTimeUpdate(fullPath, out var stream))
            return new AccessTimeSafeReader(stream, suppressesAccessTimeUpdate: true, filePath, original);

        var fallbackStream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return new AccessTimeSafeReader(fallbackStream, suppressesAccessTimeUpdate: false, filePath, original);
    }

    public void Dispose()
    {
        Stream.Dispose();

        try
        {
            if (File.GetLastAccessTimeUtc(_filePath) != _originalAccessTimeUtc)
                File.SetLastAccessTimeUtc(_filePath, _originalAccessTimeUtc);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static bool TryOpenWithoutAccessTimeUpdate(string path, out FileStream stream)
    {
        stream = null!;

        var handle = CreateFileW(
            path,
            GenericRead | FileWriteAttributes,
            ShareAll,
            IntPtr.Zero,
            OpenExisting,
            FileAttributeNormal,
            IntPtr.Zero);

        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            handle.Dispose();

            if (error == ErrorFileNotFound)
                throw new FileNotFoundException("File or stream not found.", path);

            return false;
        }

        long suppressUpdate = -1;
        if (!SetFileTime(handle, IntPtr.Zero, ref suppressUpdate, IntPtr.Zero))
        {
            handle.Dispose();
            return false;
        }

        stream = new FileStream(handle, FileAccess.Read, bufferSize: 4096, isAsync: false);
        return true;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileTime(
        SafeFileHandle hFile,
        IntPtr lpCreationTime,
        ref long lpLastAccessTime,
        IntPtr lpLastWriteTime);
}
