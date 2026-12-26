using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PrintOnAnyPaper.App.Behaviors;

public static class InputBehaviors
{
    #region PreventScrollValueChange

    public static readonly DependencyProperty PreventScrollValueChangeProperty =
        DependencyProperty.RegisterAttached(
            "PreventScrollValueChange",
            typeof(bool),
            typeof(InputBehaviors),
            new PropertyMetadata(false, OnPreventScrollValueChangeChanged));

    public static bool GetPreventScrollValueChange(DependencyObject obj)
        => (bool)obj.GetValue(PreventScrollValueChangeProperty);

    public static void SetPreventScrollValueChange(DependencyObject obj, bool value)
        => obj.SetValue(PreventScrollValueChangeProperty, value);

    private static void OnPreventScrollValueChangeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        bool enable = e.NewValue is bool b && b;

        if (d is ComboBox comboBox)
        {
            comboBox.PreviewMouseWheel -= ComboBox_PreviewMouseWheel;
            comboBox.MouseWheel -= ComboBox_MouseWheel;
            if (enable)
            {
                comboBox.PreviewMouseWheel += ComboBox_PreviewMouseWheel;
                comboBox.MouseWheel += ComboBox_MouseWheel;
            }
        }
        else if (d is Slider slider)
        {
            slider.PreviewMouseWheel -= Slider_PreviewMouseWheel;
            slider.MouseWheel -= Slider_MouseWheel;
            if (enable)
            {
                slider.PreviewMouseWheel += Slider_PreviewMouseWheel;
                slider.MouseWheel += Slider_MouseWheel;
            }
        }
        else if (d is TextBox textBox)
        {
            textBox.PreviewMouseWheel -= TextBox_PreviewMouseWheel;
            if (enable)
            {
                textBox.PreviewMouseWheel += TextBox_PreviewMouseWheel;
            }
        }
    }

    private static void ComboBox_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ComboBox cb) return;
        if (!cb.IsDropDownOpen)
        {
            e.Handled = true;
            ForwardMouseWheelToParent(cb, e);
        }
    }

    private static void ComboBox_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ComboBox cb) return;
        if (!cb.IsDropDownOpen)
        {
            e.Handled = true;
        }
    }

    private static void Slider_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not Slider slider) return;
        e.Handled = true;
        ForwardMouseWheelToParent(slider, e);
    }

    private static void Slider_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
    }

    private static void TextBox_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not TextBox tb) return;
        if (!tb.AcceptsReturn && tb.VerticalScrollBarVisibility is ScrollBarVisibility.Disabled or ScrollBarVisibility.Hidden)
        {
            e.Handled = true;
            ForwardMouseWheelToParent(tb, e);
        }
    }

    public static void ForwardMouseWheelToParent(DependencyObject source, MouseWheelEventArgs e)
    {
        DependencyObject? current = GetParentObject(source);
        while (current is not null)
        {
            if (current is UIElement parentElement)
            {
                var forwarded = new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
                {
                    RoutedEvent = UIElement.MouseWheelEvent,
                    Source = source
                };
                parentElement.RaiseEvent(forwarded);
                return;
            }
            current = GetParentObject(current);
        }
    }

    private static DependencyObject? GetParentObject(DependencyObject child)
    {
        if (child is Visual or System.Windows.Media.Media3D.Visual3D)
        {
            var visualParent = VisualTreeHelper.GetParent(child);
            if (visualParent is not null) return visualParent;
        }
        return LogicalTreeHelper.GetParent(child);
    }

    #endregion

    #region SelectAllOnFocus

    public static readonly DependencyProperty SelectAllOnFocusProperty =
        DependencyProperty.RegisterAttached(
            "SelectAllOnFocus",
            typeof(bool),
            typeof(InputBehaviors),
            new PropertyMetadata(false, OnSelectAllOnFocusChanged));

    public static bool GetSelectAllOnFocus(DependencyObject obj)
        => (bool)obj.GetValue(SelectAllOnFocusProperty);

    public static void SetSelectAllOnFocus(DependencyObject obj, bool value)
        => obj.SetValue(SelectAllOnFocusProperty, value);

    private static void OnSelectAllOnFocusChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox tb) return;
        tb.GotKeyboardFocus -= TextBox_GotKeyboardFocus;
        tb.PreviewMouseLeftButtonDown -= TextBox_SelectAllPreviewMouseLeftButtonDown;
        if (e.NewValue is bool b && b)
        {
            tb.GotKeyboardFocus += TextBox_GotKeyboardFocus;
            tb.PreviewMouseLeftButtonDown += TextBox_SelectAllPreviewMouseLeftButtonDown;
        }
    }

    private static void TextBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox tb)
        {
            tb.SelectAll();
        }
    }

    private static void TextBox_SelectAllPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is TextBox tb && !tb.IsKeyboardFocusWithin)
        {
            tb.Focus();
            e.Handled = true;
        }
    }

    #endregion

    #region NumericStep & IsIntegerOnly

    public static readonly DependencyProperty NumericStepProperty =
        DependencyProperty.RegisterAttached(
            "NumericStep",
            typeof(double),
            typeof(InputBehaviors),
            new PropertyMetadata(0.0, OnNumericStepChanged));

    public static double GetNumericStep(DependencyObject obj)
        => (double)obj.GetValue(NumericStepProperty);

    public static void SetNumericStep(DependencyObject obj, double value)
        => obj.SetValue(NumericStepProperty, value);

    public static readonly DependencyProperty IsIntegerOnlyProperty =
        DependencyProperty.RegisterAttached(
            "IsIntegerOnly",
            typeof(bool),
            typeof(InputBehaviors),
            new PropertyMetadata(false));

    public static bool GetIsIntegerOnly(DependencyObject obj)
        => (bool)obj.GetValue(IsIntegerOnlyProperty);

    public static void SetIsIntegerOnly(DependencyObject obj, bool value)
        => obj.SetValue(IsIntegerOnlyProperty, value);

    private static void OnNumericStepChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox tb) return;
        tb.PreviewKeyDown -= NumericTextBox_PreviewKeyDown;
        tb.LostKeyboardFocus -= NumericTextBox_LostKeyboardFocus;
        if (e.NewValue is double step && step > 0)
        {
            tb.PreviewKeyDown += NumericTextBox_PreviewKeyDown;
            tb.LostKeyboardFocus += NumericTextBox_LostKeyboardFocus;
        }
    }

    private static void NumericTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox tb || tb.IsReadOnly) return;

        if (e.Key == Key.Escape)
        {
            tb.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
            tb.SelectAll();
            e.Handled = true;
            return;
        }

        if (e.Key is not (Key.Up or Key.Down)) return;

        double baseStep = GetNumericStep(tb);
        if (baseStep <= 0) return;

        if (!TryParseDouble(tb.Text, out double value)) return;

        bool isInt = GetIsIntegerOnly(tb);
        double step = baseStep;
        var mods = Keyboard.Modifiers;
        if ((mods & ModifierKeys.Shift) == ModifierKeys.Shift)
        {
            step = isInt ? baseStep * 5.0 : baseStep * 10.0;
        }
        else if (!isInt && (mods & ModifierKeys.Control) == ModifierKeys.Control)
        {
            step = baseStep * 0.1;
        }

        double next = e.Key == Key.Up ? value + step : value - step;
        tb.Text = isInt
            ? Math.Round(next).ToString("0", CultureInfo.CurrentCulture)
            : Math.Round(next, 3).ToString("0.###", CultureInfo.CurrentCulture);

        tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        tb.SelectAll();
        e.Handled = true;
    }

    private static void NumericTextBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is not TextBox tb || tb.IsReadOnly) return;
        if (Validation.GetHasError(tb) || string.IsNullOrWhiteSpace(tb.Text) || !TryParseDouble(tb.Text, out _))
        {
            tb.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
        }
    }

    private static bool TryParseDouble(string text, out double value)
    {
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value)) return true;
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    #endregion

    #region DoubleClickResetValue

    public static readonly DependencyProperty DoubleClickResetValueProperty =
        DependencyProperty.RegisterAttached(
            "DoubleClickResetValue",
            typeof(double?),
            typeof(InputBehaviors),
            new PropertyMetadata(null, OnDoubleClickResetValueChanged));

    public static double? GetDoubleClickResetValue(DependencyObject obj)
        => (double?)obj.GetValue(DoubleClickResetValueProperty);

    public static void SetDoubleClickResetValue(DependencyObject obj, double? value)
        => obj.SetValue(DoubleClickResetValueProperty, value);

    private static readonly MouseButtonEventHandler SliderDoubleClickHandler = Slider_PreviewMouseLeftButtonDown;

    private static void OnDoubleClickResetValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Slider slider) return;
        slider.RemoveHandler(UIElement.PreviewMouseLeftButtonDownEvent, SliderDoubleClickHandler);
        if (e.NewValue is double)
        {
            slider.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, SliderDoubleClickHandler, handledEventsToo: true);
        }
    }

    private static void Slider_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Slider slider) return;
        if (e.ClickCount == 2 && GetDoubleClickResetValue(slider) is double resetVal)
        {
            slider.Value = Math.Clamp(resetVal, slider.Minimum, slider.Maximum);
            e.Handled = true;
        }
    }

    #endregion
}
