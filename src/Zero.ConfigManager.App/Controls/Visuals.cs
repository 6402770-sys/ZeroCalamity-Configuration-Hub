using System.Windows;
using System.Windows.Media;

namespace Zero.ConfigManager.App.Controls;

/// <summary>Attached properties that let one control template serve several style variants.</summary>
public static class Visuals
{
    public static readonly DependencyProperty HoverBrushProperty = DependencyProperty.RegisterAttached(
        "HoverBrush", typeof(Brush), typeof(Visuals), new PropertyMetadata(null));

    public static Brush? GetHoverBrush(DependencyObject d) => (Brush?)d.GetValue(HoverBrushProperty);

    public static void SetHoverBrush(DependencyObject d, Brush? value) => d.SetValue(HoverBrushProperty, value);

    public static readonly DependencyProperty IsAccentProperty = DependencyProperty.RegisterAttached(
        "IsAccent", typeof(bool), typeof(Visuals), new PropertyMetadata(false));

    public static bool GetIsAccent(DependencyObject d) => (bool)d.GetValue(IsAccentProperty);

    public static void SetIsAccent(DependencyObject d, bool value) => d.SetValue(IsAccentProperty, value);

}
