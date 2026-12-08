using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace Zero.ConfigManager.App.Controls;

/// <summary>
/// WPF has no letter-spacing property, so this TextBlock inserts hair spaces between the characters of
/// <see cref="SpacedText"/> (optionally upper-casing it). Bind or set <see cref="SpacedText"/> instead of <c>Text</c>.
/// </summary>
public class SpacedTextBlock : TextBlock
{
    private const char HairSpace = '\u200A';

    public static readonly DependencyProperty SpacedTextProperty = DependencyProperty.Register(
        nameof(SpacedText), typeof(string), typeof(SpacedTextBlock), new PropertyMetadata("", OnChanged));

    public static readonly DependencyProperty SpacingProperty = DependencyProperty.Register(
        nameof(Spacing), typeof(int), typeof(SpacedTextBlock), new PropertyMetadata(1, OnChanged));

    public static readonly DependencyProperty IsUpperCaseProperty = DependencyProperty.Register(
        nameof(IsUpperCase), typeof(bool), typeof(SpacedTextBlock), new PropertyMetadata(true, OnChanged));

    public string? SpacedText { get => (string?)GetValue(SpacedTextProperty); set => SetValue(SpacedTextProperty, value); }

    /// <summary>Number of hair spaces between two characters.</summary>
    public int Spacing { get => (int)GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }

    public bool IsUpperCase { get => (bool)GetValue(IsUpperCaseProperty); set => SetValue(IsUpperCaseProperty, value); }

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((SpacedTextBlock)d).Rebuild();

    private void Rebuild()
    {
        var source = SpacedText ?? "";
        if (IsUpperCase) source = source.ToUpperInvariant();
        var gap = Math.Max(0, Spacing);
        if (gap == 0 || source.Length < 2)
        {
            Text = source;
            return;
        }
        var sb = new StringBuilder(source.Length * (gap + 1));
        for (var i = 0; i < source.Length; i++)
        {
            sb.Append(source[i]);
            if (i < source.Length - 1 && source[i] != ' ' && source[i + 1] != ' ')
                sb.Append(HairSpace, gap);
        }
        Text = sb.ToString();
    }
}
