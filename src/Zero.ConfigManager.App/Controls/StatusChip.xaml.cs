using System.Windows;
using System.Windows.Controls;
using Zero.ConfigManager.App.ViewModels;

namespace Zero.ConfigManager.App.Controls;

/// <summary>Small pill with a tone (Neutral, Success, Warning, Error) and text.</summary>
public partial class StatusChip : UserControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(StatusChip), new PropertyMetadata(""));

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(StatusKind), typeof(StatusChip), new PropertyMetadata(StatusKind.Neutral));

    static StatusChip()
    {
        HorizontalAlignmentProperty.OverrideMetadata(typeof(StatusChip), new FrameworkPropertyMetadata(HorizontalAlignment.Left));
        VerticalAlignmentProperty.OverrideMetadata(typeof(StatusChip), new FrameworkPropertyMetadata(VerticalAlignment.Center));
    }

    public StatusChip() => InitializeComponent();

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }

    public StatusKind Kind { get => (StatusKind)GetValue(KindProperty); set => SetValue(KindProperty, value); }
}
