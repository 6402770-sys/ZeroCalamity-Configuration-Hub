using System.Windows.Controls;

namespace Zero.ConfigManager.App.Controls;

/// <summary>A settings row. Its DataContext is a <see cref="ViewModels.SettingItemViewModel"/>.</summary>
public partial class SettingCard : UserControl
{
    public SettingCard() => InitializeComponent();
}
