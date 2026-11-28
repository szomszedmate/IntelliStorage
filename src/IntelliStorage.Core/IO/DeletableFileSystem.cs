using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace IntelliStorage.Core.IO;

/// <summary>
/// The file-system operations a deletion needs, behind an interface so that the decision logic above it can
/// be tested without putting real files at risk.
/// </summary>
public interface IDeletableFileSystem
{
    bool Exists(string path);

    /// <summary>Whether another program is holding the file open in a way that forbids deleting it.</summary>
    bool IsInUse(string path);

    /// <summary>Moves the file to the Recycle Bin. Throws if it cannot.</summary>
    void SendToRecycleBin(string path);
}

/// <summary>
/// The real file system, deleting to the Recycle Bin.
///
/// Never <see cref="File.Delete(string)"/>: a recommendation engine is allowed to be wrong, so every
/// deletion it causes has to be reversible from outside the app as well as inside it.
/// </summary>
public sealed class WindowsDeletableFileSystem : IDeletableFileSystem
{
    public bool Exists(string path) => File.Exists(path);

    /// <summary>
    /// Asks for the file exclusively and reports whether that was refused.
    ///
    /// This is advisory: a program can open the file in the moment between the question and the deletion.
    /// It still catches the common case — the running program, the open document — and when it misses,
    /// Windows refuses the deletion itself and the error is reported per file.
    /// </summary>
    public bool IsInUse(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            // Read-only or no permission. Not "in use" — let the deletion itself produce the real error.
            return false;
        }
    }

    public void SendToRecycleBin(string path)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("The Recycle Bin is only available on Windows.");

        Recycle(path);
    }

    [SupportedOSPlatform("windows")]
    private static void Recycle(string path)
    {
        var operation = new ShFileOpStruct
        {
            wFunc = FoDelete,
            // The list is double-null-terminated: one terminator for the single entry, one for the list.
            pFrom = Path.GetFullPath(path) + '\0' + '\0',
            fFlags = FofAllowUndo | FofNoConfirmation | FofNoErrorUi | FofSilent | FofNoConfirmMkDir,
        };

        var result = SHFileOperation(ref operation);

        if (result != 0)
            throw new IOException($"The file could not be moved to the Recycle Bin (shell error {result}).");

        if (operation.fAnyOperationsAborted)
            throw new IOException("The move to the Recycle Bin was aborted.");
    }

    private const uint FoDelete = 0x0003;
    private const ushort FofSilent = 0x0004;
    private const ushort FofNoConfirmation = 0x0010;
    private const ushort FofAllowUndo = 0x0040; // the whole point: this is what makes it the Recycle Bin
    private const ushort FofNoConfirmMkDir = 0x0200;
    private const ushort FofNoErrorUi = 0x0400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOpStruct
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int SHFileOperation(ref ShFileOpStruct lpFileOp);
}

/// <summary>
/// Runs work on a single-threaded-apartment thread.
///
/// The shell call behind <see cref="WindowsDeletableFileSystem.SendToRecycleBin"/> is COM underneath, and
/// COM wants an apartment it recognises. A thread-pool thread is not one, so a whole batch of deletions is
/// run here instead — off the UI thread, but still somewhere the shell is happy to be called from.
/// </summary>
public static class StaThread
{
    public static Task<T> RunAsync<T>(Func<T> work)
    {
        if (!OperatingSystem.IsWindows())
            return Task.Run(work); // no apartments to worry about anywhere else

        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);

        var thread = new Thread(() =>
        {
            try
            {
                completion.SetResult(work());
            }
            catch (Exception ex)
            {
                completion.SetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "IntelliStorage deletion",
        };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        return completion.Task;
    }
}
