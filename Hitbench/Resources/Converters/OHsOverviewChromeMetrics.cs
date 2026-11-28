using System.Windows;
using System.Windows.Media;

namespace Hitbench.Resources.Converters;

public sealed record OHsOverviewChromeMetrics(
    CornerRadius OverviewCorners,
    CornerRadius HighlightCorners,
    CornerRadius HaloCorners,
    CornerRadius OutlineCorners,
    Thickness HaloThickness,
    Thickness OutlineThickness,
    Geometry WaveformClip);
