using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Zero.ConfigManager.App.Infrastructure;

namespace Zero.ConfigManager.App.Controls;

/// <summary>Numeric text box: commits on Enter/focus loss, clamps to Minimum/Maximum, Up/Down step the value.</summary>
public class NumberBox : TextBox
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(NumberBox),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnValueChanged));

    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
        nameof(Minimum), typeof(double), typeof(NumberBox), new PropertyMetadata(double.MinValue));

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(NumberBox), new PropertyMetadata(double.MaxValue));

    public static readonly DependencyProperty StepProperty = DependencyProperty.Register(
        nameof(Step), typeof(double), typeof(NumberBox), new PropertyMetadata(1d));

    public static readonly DependencyProperty IsIntegerProperty = DependencyProperty.Register(
        nameof(IsInteger), typeof(bool), typeof(NumberBox), new PropertyMetadata(false, OnValueChanged));

    public NumberBox()
    {
        Text = NumberFormat.Format(0);
    }

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    public double Minimum { get => (double)GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }

    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }

    public double Step { get => (double)GetValue(StepProperty); set => SetValue(StepProperty, value); }

    public bool IsInteger { get => (bool)GetValue(IsIntegerProperty); set => SetValue(IsIntegerProperty, value); }

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var box = (NumberBox)d;
        if (!box.IsKeyboardFocusWithin) box.ShowValue();
    }

    private void ShowValue() => Text = NumberFormat.Format(Value, IsInteger);

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        Commit();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                Commit();
                SelectAll();
                e.Handled = true;
                return;
            case Key.Escape:
                ShowValue();
                SelectAll();
                e.Handled = true;
                return;
            case Key.Up or Key.Down:
                Commit();
                var step = Step > 0 ? Step : 1;
                SetNumber(Clamp(Value + (e.Key == Key.Up ? step : -step)));
                ShowValue();
                SelectAll();
                e.Handled = true;
                return;
        }
        base.OnKeyDown(e);
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        SelectAll();
    }

    private void Commit()
    {
        if (NumberFormat.TryParse(Text, out var parsed)) SetNumber(Clamp(parsed));
        ShowValue();
    }

    private double Clamp(double v)
    {
        v = Math.Min(Math.Max(v, Minimum), Maximum);
        return IsInteger ? Math.Round(v) : v;
    }

    private void SetNumber(double v)
    {
        if (v != Value) SetCurrentValue(ValueProperty, v);
    }
}
