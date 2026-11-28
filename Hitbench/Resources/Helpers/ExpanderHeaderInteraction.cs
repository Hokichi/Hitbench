using System.Windows;

namespace Hitbench.Resources.Helpers;

public static class ExpanderHeaderInteraction
{
    public static readonly DependencyProperty IsToggleEnabledProperty = DependencyProperty.RegisterAttached(
        "IsToggleEnabled", typeof(bool), typeof(ExpanderHeaderInteraction), new FrameworkPropertyMetadata(true));

    public static bool GetIsToggleEnabled(DependencyObject target) => (bool)target.GetValue(IsToggleEnabledProperty);
    public static void SetIsToggleEnabled(DependencyObject target, bool value) => target.SetValue(IsToggleEnabledProperty, value);
}
