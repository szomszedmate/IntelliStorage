using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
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
        if (sender is not DataGrid { SelectedItem: RecommendationRow row } || DataContext is not MainViewModel viewModel)
            return;

        var textBlock = (e.Source as Visual)?.FindAncestorOfType<TextBlock>(includeSelf: true);
        if (textBlock is null || textBlock.Text != row.Path)
            return;

        viewModel.OpenContainingFolderCommand.Execute(row);
    }
}