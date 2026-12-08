using System.Windows;
using System.Windows.Controls;
using Zero.ConfigManager.App.ViewModels;

namespace Zero.ConfigManager.App.Controls;

/// <summary>Picks the editor template of a setting card from <see cref="SettingItemViewModel.EditorKind"/>.</summary>
public sealed class SettingEditorTemplateSelector : DataTemplateSelector
{
    public DataTemplate? Toggle { get; set; }

    public DataTemplate? Slider { get; set; }

    public DataTemplate? Number { get; set; }

    public DataTemplate? Choice { get; set; }

    public DataTemplate? Text { get; set; }

    public override DataTemplate? SelectTemplate(object? item, DependencyObject container) => (item as SettingItemViewModel)?.EditorKind switch
    {
        SettingEditorKind.Toggle => Toggle,
        SettingEditorKind.Slider => Slider,
        SettingEditorKind.Number => Number,
        SettingEditorKind.Choice => Choice,
        SettingEditorKind.Text => Text,
        _ => null,
    };
}
