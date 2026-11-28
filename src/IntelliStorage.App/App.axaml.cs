using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using IntelliStorage.App.Services;
using IntelliStorage.App.ViewModels;
using IntelliStorage.App.Views;

namespace IntelliStorage.App;

public partial class App : Application
{
    private MainWindow? _mainWindow;
    private bool _isExiting;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _mainWindow = new MainWindow();
            var mainViewModel = new MainViewModel(new StorageProviderFolderPickerService(_mainWindow));
            mainViewModel.Initialize(); // loads the saved analysis rules, then initialises the AI tab
            _mainWindow.DataContext = mainViewModel;
            _mainWindow.Closing += OnMainWindowClosing;
            desktop.MainWindow = _mainWindow;
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void OnMainWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_isExiting)
            return;

        e.Cancel = true;
        _mainWindow?.Hide();
    }

    private void OnTrayOpenClicked(object? sender, EventArgs e)
    {
        _mainWindow?.Show();
        _mainWindow?.Activate();
    }

    private void OnTrayExitClicked(object? sender, EventArgs e)
    {
        _isExiting = true;

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.Shutdown();
    }
}