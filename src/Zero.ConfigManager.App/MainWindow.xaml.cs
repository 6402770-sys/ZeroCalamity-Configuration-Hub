using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using Zero.ConfigManager.App.Infrastructure;
using Zero.ConfigManager.App.ViewModels;

namespace Zero.ConfigManager.App;

/// <summary>Window shell. Code-behind is limited to view concerns: chrome buttons, maximized layout, Ctrl+F focus, scroll reset.</summary>
public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow(MainViewModel viewModel)
    {
        _viewModel = viewModel;
        DataContext = viewModel;
        InitializeComponent();
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.WindowWidth = Width;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.CurrentPage)) PageScroll.ScrollToTop();
    }

    private void OnSourceInitialized(object? sender, EventArgs e) => WindowBackdrop.TryApplyMica(this);

    private void OnSizeChanged(object sender, SizeChangedEventArgs e) => _viewModel.WindowWidth = e.NewSize.Width;

    private void OnStateChanged(object? sender, EventArgs e)
    {
        // A chromeless maximized window overhangs the screen by the resize border; pull the content back in.
        RootGrid.Margin = WindowState == WindowState.Maximized ? SystemParameters.WindowResizeBorderThickness : new Thickness(0);
    }

    private void OnFind(object sender, ExecutedRoutedEventArgs e)
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

    private void OnMaximizeRestore(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }

    private void OnClose(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);
}
