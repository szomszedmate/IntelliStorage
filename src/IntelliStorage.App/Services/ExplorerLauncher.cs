using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace IntelliStorage.App.Services;

/// <summary>
/// Shows a file in Windows Explorer. The first call opens a window; later calls reuse that same
/// window (navigate + select) instead of piling up new ones. Only a window this app opened itself
/// is ever reused, never one the user opened.
/// </summary>
public static class ExplorerLauncher
{
    private const int ReadyStateComplete = 4;
    private const int SelectAndFocus = 0x1D; // select, deselect others, ensure visible, focus
    private const int RestoreWindow = 9;

    private static long _ownedWindowHandle;

    /// <summary>Returns an error message, or null on success.</summary>
    public static async Task<string?> ShowFileAsync(string filePath)
    {
        var folder = Path.GetDirectoryName(filePath);
        if (string.IsNullOrEmpty(folder))
            return "The file has no folder.";

        try
        {
            if (OperatingSystem.IsWindows() && await TryReuseOwnedWindowAsync(folder, filePath))
                return null;

            await OpenNewWindowAsync(filePath, folder);
            return null;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return ex.Message;
        }
    }

    [SupportedOSPlatform("windows")]
    private static async Task<bool> TryReuseOwnedWindowAsync(string folder, string filePath)
    {
        if (_ownedWindowHandle == 0)
            return false;

        try
        {
            dynamic? owned = null;
            foreach (var (handle, window) in EnumerateWindows())
            {
                if (handle == _ownedWindowHandle)
                {
                    owned = window;
                    break;
                }
            }

            if (owned is null)
            {
                _ownedWindowHandle = 0; // the user closed it
                return false;
            }

            owned.Navigate2(folder);
            await WaitUntilShowingAsync(owned, folder);
            SelectFile(owned, filePath);
            BringToFront(_ownedWindowHandle);
            return true;
        }
        catch (COMException)
        {
            _ownedWindowHandle = 0;
            return false;
        }
    }

    private static async Task OpenNewWindowAsync(string filePath, string folder)
    {
        var before = OperatingSystem.IsWindows() ? SnapshotHandles() : new HashSet<long>();

        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"/select,\"{filePath}\"",
            UseShellExecute = true,
        });

        if (!OperatingSystem.IsWindows())
            return;

        // Remember the window Explorer just opened for this folder, so the next call can reuse it.
        for (var attempt = 0; attempt < 30; attempt++)
        {
            await Task.Delay(100);

            try
            {
                foreach (var (handle, window) in EnumerateWindows())
                {
                    if (!before.Contains(handle) && IsShowing(window, folder))
                    {
                        _ownedWindowHandle = handle;
                        return;
                    }
                }
            }
            catch (COMException)
            {
            }
        }
    }

    [SupportedOSPlatform("windows")]
    private static HashSet<long> SnapshotHandles()
    {
        try
        {
            return EnumerateWindows().Select(w => w.Handle).ToHashSet();
        }
        catch (COMException)
        {
            return new HashSet<long>();
        }
    }

    [SupportedOSPlatform("windows")]
    private static IEnumerable<(long Handle, dynamic Window)> EnumerateWindows()
    {
        var type = Type.GetTypeFromProgID("Shell.Application");
        if (type is null)
            yield break;

        dynamic shell = Activator.CreateInstance(type)!;
        dynamic windows = shell.Windows();
        int count = windows.Count;

        for (var i = 0; i < count; i++)
        {
            dynamic? window;
            long handle;

            try
            {
                window = windows.Item(i);
                handle = Convert.ToInt64((object)window.HWND);
            }
            catch (COMException)
            {
                continue;
            }

            if (window is not null)
                yield return (handle, window);
        }
    }

    private static bool IsShowing(dynamic window, string folder)
    {
        try
        {
            string url = window.LocationURL;
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !uri.IsFile)
                return false;

            return string.Equals(
                Path.TrimEndingDirectorySeparator(uri.LocalPath),
                Path.TrimEndingDirectorySeparator(folder),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (COMException)
        {
            return false;
        }
    }

    private static async Task WaitUntilShowingAsync(dynamic window, string folder)
    {
        // Navigate2 is asynchronous, and the old page still reports "complete" for a moment,
        // so wait for the new location AND a finished load.
        for (var attempt = 0; attempt < 30; attempt++)
        {
            try
            {
                if (IsShowing(window, folder) && (int)window.ReadyState == ReadyStateComplete)
                    return;
            }
            catch (COMException)
            {
            }

            await Task.Delay(100);
        }
    }

    private static void SelectFile(dynamic window, string filePath)
    {
        try
        {
            dynamic document = window.Document;
            dynamic? item = document.Folder.ParseName(Path.GetFileName(filePath));
            if (item is not null)
                document.SelectItem(item, SelectAndFocus);
        }
        catch (COMException)
        {
            // The folder is shown even if the file could not be selected.
        }
    }

    private static void BringToFront(long handle)
    {
        var hwnd = new IntPtr(handle);
        if (IsIconic(hwnd))
            ShowWindow(hwnd, RestoreWindow);

        SetForegroundWindow(hwnd);
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);
}
