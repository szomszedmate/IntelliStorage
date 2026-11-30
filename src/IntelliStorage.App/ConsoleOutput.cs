using System.Runtime.InteropServices;

namespace IntelliStorage.App;

// Attaches to the console the app was started from, for command-line output.
public static class ConsoleOutput
{
    private const uint AttachParentProcess = 0xFFFFFFFF;

    public static void AttachToParent()
    {
        if (!OperatingSystem.IsWindows())
            return; // stdout already works everywhere else

        if (!AttachConsole(AttachParentProcess))
            return;

        // The streams were bound to nothing when the process started, so they have to be reopened.
        try
        {
            var output = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
            var errors = new StreamWriter(Console.OpenStandardError()) { AutoFlush = true };
            Console.SetOut(output);
            Console.SetError(errors);
        }
        catch (IOException)
        {
            // Nothing to attach to after all; the caller's output is lost but nothing breaks.
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(uint processId);
}
