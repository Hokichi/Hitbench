using System.Globalization;
using System.Windows;
using System.Windows.Data;
using Hitbench.Resources.Converters;

namespace Hitbench.Test.Presentation;

public sealed class OHsOverviewChromeMetricsConverterTests
{
    private readonly OHsOverviewChromeMetricsConverter converter = new();

    [TestCase(0, 1, 8)]
    [TestCase(254, 8, 1)]
    [TestCase(127, 8, 8)]
    public void NarrowHighlightMatchesOnlyTouchingCorners(double left, double leftRadius, double rightRadius)
    {
        var metrics = Convert(256, 40, left, 2);

        Assert.That(metrics.HighlightCorners, Is.EqualTo(new CornerRadius(1)));
        Assert.That(metrics.OverviewCorners, Is.EqualTo(new CornerRadius(leftRadius, rightRadius, rightRadius, leftRadius)));
    }

    [TestCase(255d)]
    [TestCase(254.99999999d)]
    public void ClippedHighlightKeepsAnInteriorAndMeetsTheRightEdge(double left)
    {
        var metrics = Convert(256, 40, left, 1);
        var halo = metrics.HaloThickness.Left;
        var outline = metrics.OutlineThickness.Left;

        Assert.That(metrics.OverviewCorners, Is.EqualTo(new CornerRadius(8, 0.5, 0.5, 8)));
        Assert.That(metrics.HighlightCorners, Is.EqualTo(new CornerRadius(0.5)));
        Assert.That(2 * (halo + outline), Is.LessThan(1));
        Assert.That(metrics.HaloCorners.TopLeft + halo / 2, Is.EqualTo(0.5));
        Assert.That(metrics.OutlineCorners.TopLeft + outline / 2 + halo, Is.EqualTo(0.5));
    }

    [TestCase(0d, 0.5d, 255.5d)]
    [TestCase(254d, 255.5d, 0.5d)]
    public void WaveformClipUsesTheCurrentRadiusAtEachEnd(double left, double tightCornerX, double wideCornerX)
    {
        var clip = Convert(256, 40, left, 2).WaveformClip;

        Assert.That(clip.FillContains(new Point(tightCornerX, 0.5)), Is.True);
        Assert.That(clip.FillContains(new Point(wideCornerX, 0.5)), Is.False);
        Assert.That(clip.FillContains(new Point(wideCornerX, 39.5)), Is.False);
        Assert.That(clip.FillContains(new Point(wideCornerX, 20)), Is.True);
    }

    [TestCase(40, 256, 8)]
    [TestCase(6, 30, 3)]
    public void FullWidthAndShortSurfacesFitTheAvailableSpace(double height, double width, double radius)
    {
        var metrics = Convert(256, height, 0, width);

        Assert.That(metrics.OverviewCorners, Is.EqualTo(new CornerRadius(radius)));
        Assert.That(metrics.HighlightCorners, Is.EqualTo(new CornerRadius(radius)));
    }

    [TestCase(0, 40, 2)]
    [TestCase(256, 0, 2)]
    [TestCase(256, 40, 0)]
    public void EmptyGeometryHasNoHighlightOrStrokes(double surfaceWidth, double height, double width)
    {
        var metrics = Convert(surfaceWidth, height, 0, width);

        Assert.That(metrics.HighlightCorners, Is.EqualTo(default(CornerRadius)));
        Assert.That(metrics.HaloThickness, Is.EqualTo(default(Thickness)));
        Assert.That(metrics.OutlineThickness, Is.EqualTo(default(Thickness)));
    }

    [Test]
    public void InvalidInputsAreUnsetAndValidInputsRecover()
    {
        foreach (var width in new[] { DependencyProperty.UnsetValue, (object)double.PositiveInfinity })
        {
            Assert.That(converter.Convert([256d, 40d, 0d, width, new CornerRadius(8), new Thickness(2)],
                typeof(object), null!, CultureInfo.InvariantCulture), Is.SameAs(DependencyProperty.UnsetValue));
        }

        Assert.That(Convert(256, 40, 0, 2).HighlightCorners, Is.EqualTo(new CornerRadius(1)));
    }

    [Test]
    public void ReversePreservesBindingSources() =>
        Assert.That(converter.ConvertBack(new object(), [typeof(double), typeof(Thickness)], null!, CultureInfo.InvariantCulture),
            Is.EqualTo(new[] { Binding.DoNothing, Binding.DoNothing }));

    private OHsOverviewChromeMetrics Convert(double surfaceWidth, double height, double left, double width) =>
        (OHsOverviewChromeMetrics)converter.Convert([surfaceWidth, height, left, width, new CornerRadius(8), new Thickness(2)],
            typeof(object), null!, CultureInfo.InvariantCulture);
}
