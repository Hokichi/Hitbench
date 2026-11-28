using System.Windows;

namespace Hitbench.Resources.Helpers;

public static class TextInputValidation
{
    public static readonly DependencyProperty ShowErrorBorderProperty = DependencyProperty.RegisterAttached(
        "ShowErrorBorder", typeof(bool), typeof(TextInputValidation), new FrameworkPropertyMetadata(true));

    public static bool GetShowErrorBorder(DependencyObject target) => (bool)target.GetValue(ShowErrorBorderProperty);
    public static void SetShowErrorBorder(DependencyObject target, bool value) => target.SetValue(ShowErrorBorderProperty, value);
}
