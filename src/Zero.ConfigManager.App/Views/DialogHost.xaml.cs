using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Zero.ConfigManager.App.Services;

namespace Zero.ConfigManager.App.Views;

/// <summary>Modal dialog layer. Code-behind is limited to view concerns: initial focus and Esc.</summary>
public partial class DialogHost : UserControl
{
    public DialogHost() => InitializeComponent();

    private void OnPrimaryLoaded(object sender, RoutedEventArgs e) => ((Button)sender).Focus();

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || DataContext is not DialogService { Current: { } dialog }) return;
        // Esc cancels; a dialog without a cancel button closes through its primary button.
        var command = dialog.HasCancel ? dialog.CancelCommand : dialog.ConfirmCommand;
        if (command.CanExecute(null)) command.Execute(null);
        e.Handled = true;
    }
}
