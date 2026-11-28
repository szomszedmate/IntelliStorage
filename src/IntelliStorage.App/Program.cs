using Avalonia;
using System;

namespace IntelliStorage.App;

sealed class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
        // Checked before Avalonia starts: seeding writes files and exits, with no window and no UI thread.
        var seed = DemoDataSeeder.TryParse(args, AppContext.BaseDirectory, out var error);
        if (seed is not null)
        {
            // This is a windowed application, so it has no console of its own: without borrowing the one
            // it was started from, everything written below would go nowhere.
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
