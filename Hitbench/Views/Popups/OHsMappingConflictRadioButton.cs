using System.Windows;
using System.Windows.Media;
using Hitbench.Resources.CustomControls;

namespace Hitbench.Views.Popups;

public sealed class OHsMappingConflictRadioButton : BalloonRadioButton
{
    protected override Brush ResolveHoveredBackground() =>
        SystemParameters.HighContrast ? base.ResolveHoveredBackground() : HoveredBackground;

    protected override Brush ResolvePressedBackground() =>
        SystemParameters.HighContrast ? base.ResolvePressedBackground() : PressedBackground ?? HoveredBackground;

    protected override Brush ResolveForeground() =>
        !SystemParameters.HighContrast ? Foreground :
        !IsEnabled ? SystemColors.GrayTextBrush : base.ResolveForeground();
}
