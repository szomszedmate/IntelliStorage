using Avalonia.Controls;
using Avalonia.Input;
using IntelliStorage.App.ViewModels;

namespace IntelliStorage.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    private void ResultsGrid_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is DataGrid { SelectedItem: RecommendationRow row } &&
            DataContext is MainViewModel viewModel)
        {
            viewModel.OpenContainingFolderCommand.Execute(row);
        }
    }
}