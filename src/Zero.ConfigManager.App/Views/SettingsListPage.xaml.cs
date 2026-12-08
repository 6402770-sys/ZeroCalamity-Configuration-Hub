using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Zero.ConfigManager.App.Views;

/// <summary>Virtualized settings list. Code-behind only resets the scroll position when another page view model is shown in this view.</summary>
public partial class SettingsListPage : UserControl
{
    public SettingsListPage() => InitializeComponent();

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is null) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => FindScrollViewer(List)?.ScrollToTop());
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is ScrollViewer sv) return sv;
            if (FindScrollViewer(child) is { } found) return found;
        }
        return null;
    }
}
