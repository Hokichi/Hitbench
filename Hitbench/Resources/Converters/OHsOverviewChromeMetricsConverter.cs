using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace Hitbench.Resources.Converters;

public sealed class OHsOverviewChromeMetricsConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values is not [double surfaceWidth, double surfaceHeight, double left, double width,
                CornerRadius preferredCorners, Thickness preferredStroke] ||
            !IsNonnegativeFinite(surfaceWidth) || !IsNonnegativeFinite(surfaceHeight) ||
            !IsNonnegativeFinite(left) || !IsNonnegativeFinite(width) ||
            !IsNonnegativeFinite(preferredCorners.TopLeft) || !IsNonnegativeFinite(preferredStroke.Left))
            return DependencyProperty.UnsetValue;

        var overviewRadius = Math.Min(preferredCorners.TopLeft, Math.Min(surfaceWidth, surfaceHeight) / 2);
        var highlightRadius = Math.Min(overviewRadius, width / 2);
        var tolerance = Math.Max(1, surfaceWidth) * 1e-9;
        var hasHighlight = width > 0 && surfaceWidth > 0 && surfaceHeight > 0;
        var leftRadius = hasHighlight && left <= tolerance ? highlightRadius : overviewRadius;
        var rightRadius = hasHighlight && Math.Abs(surfaceWidth - (left + width)) <= tolerance
            ? highlightRadius
            : overviewRadius;

        var outline = Math.Min(preferredStroke.Left, highlightRadius / 2);
        var halo = Math.Min(preferredStroke.Left / 2, highlightRadius / 4);

        // WPF splits CornerRadius around the centerline of a Border's stroke.
        return new OHsOverviewChromeMetrics(
            new CornerRadius(leftRadius, rightRadius, rightRadius, leftRadius),
            new CornerRadius(highlightRadius),
            new CornerRadius(highlightRadius - halo / 2),
            new CornerRadius(highlightRadius - halo - outline / 2),
            new Thickness(halo),
            new Thickness(outline),
            CreateWaveformClip(surfaceWidth, surfaceHeight, leftRadius, rightRadius));
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        Array.ConvertAll(targetTypes, _ => Binding.DoNothing);

    private static Geometry CreateWaveformClip(double width, double height, double leftRadius, double rightRadius)
    {
        if (width == 0 || height == 0)
            return Geometry.Empty;

        var clip = new StreamGeometry();
        using (var path = clip.Open())
        {
            var leftCorner = new Size(leftRadius, leftRadius);
            var rightCorner = new Size(rightRadius, rightRadius);

            path.BeginFigure(new Point(leftRadius, 0), isFilled: true, isClosed: true);
            path.LineTo(new Point(width - rightRadius, 0), true, false);
            path.ArcTo(new Point(width, rightRadius), rightCorner, 0, false, SweepDirection.Clockwise, true, false);
            path.LineTo(new Point(width, height - rightRadius), true, false);
            path.ArcTo(new Point(width - rightRadius, height), rightCorner, 0, false, SweepDirection.Clockwise, true, false);
            path.LineTo(new Point(leftRadius, height), true, false);
            path.ArcTo(new Point(0, height - leftRadius), leftCorner, 0, false, SweepDirection.Clockwise, true, false);
            path.LineTo(new Point(0, leftRadius), true, false);
            path.ArcTo(new Point(leftRadius, 0), leftCorner, 0, false, SweepDirection.Clockwise, true, false);
        }

        clip.Freeze();
        return clip;
    }

    private static bool IsNonnegativeFinite(double value) => double.IsFinite(value) && value >= 0;
}
