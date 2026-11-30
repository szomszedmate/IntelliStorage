using Avalonia;
using System;

namespace IntelliStorage.App;

sealed class Program
{
    // Avalonia is not initialized until AppMain, so do not use its APIs before that.
    [STAThread]
    public static void Main(string[] args)
    {
        // Checked before Avalonia starts: seeding writes files and exits, with no window and no UI thread.
        var seed = DemoDataSeeder.TryParse(args, AppContext.BaseDirectory, out var error);
        if (seed is not null)
        {
            // A windowed app has no console, so borrow the parent's for the output below.
            ConsoleOutput.AttachToParent();

            if (error is not null)
            {
                Console.Error.WriteLine(error);
                Environment.ExitCode = 2;
                return;
            }

            var (succeeded, output) = DemoDataSeeder.Run(seed);
            Console.WriteLine(output);
            Environment.ExitCode = succeeded ? 0 : 1;
            return;
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();
}
