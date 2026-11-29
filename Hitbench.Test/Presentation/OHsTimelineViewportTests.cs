using Hitbench.Resources.Helpers;

namespace Hitbench.Test.Presentation;

public class OHsTimelineViewportTests
{
    [TestCase(400, 200, 200, 100)]
    [TestCase(-100, 200, 0, 50)]
    [TestCase(900, 200, 450, 50)]
    [TestCase(-300, 200, 0, 0)]
    [TestCase(1200, 200, 0, 0)]
    [TestCase(-100, 2000, 0, 500)]
    public void OverviewBoundsClipToSong(double offset, double viewport, double left, double width) =>
        Assert.That(OHsTimelineViewport.GetOverviewBounds(offset, viewport, 1000, 500), Is.EqualTo((left, width)));

    [Test]
    public void OverviewCenteringAndDraggingUseTheWholeSongScale()
    {
        Assert.That(OHsTimelineViewport.GetOverviewOffset(400, 500, 1000, 200, 0, 800), Is.EqualTo(700));
        Assert.That(OHsTimelineViewport.GetOverviewOffset(0, 500, 1000, 200, 0, 800), Is.Zero);
        Assert.That(OHsTimelineViewport.GetOverviewOffset(500, 500, 1000, 200, 0, 800), Is.EqualTo(800));
        Assert.That(OHsTimelineViewport.GetOverviewDragOffset(400, 50, 500, 1000, 0, 800), Is.EqualTo(500));
        Assert.That(OHsTimelineViewport.GetOverviewDragOffset(400, -1000, 500, 1000, -100, 900), Is.EqualTo(-100));
        Assert.That(OHsTimelineViewport.GetOverviewDragOffset(400, 1000, 500, 1000, -100, 900), Is.EqualTo(900));
    }

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    public void OverviewRejectsInvalidGeometry(double width)
    {
        Assert.That(OHsTimelineViewport.GetOverviewBounds(0, 200, width, 500), Is.EqualTo((0d, 0d)));
        Assert.That(OHsTimelineViewport.GetOverviewOffset(100, width, 1000, 200, 0, 800), Is.Null);
        Assert.That(OHsTimelineViewport.GetOverviewDragOffset(400, 50, 500, width, 0, 800), Is.Null);
        Assert.That(OHsTimelineViewport.GetOverviewOffset(100, 500, 1000, 200, 800, 0), Is.Null);
        Assert.That(OHsTimelineViewport.GetOverviewOffset(double.NaN, 500, 1000, 200, 0, 800), Is.Null);
    }

    [TestCase(0, -100)]
    [TestCase(5, 400)]
    [TestCase(10, 900)]
    public void StaticCoordinatesKeepPlaybackAtCenter(double seconds, double offset)
    {
        Assert.That(OHsTimelineViewport.GetHorizontalBounds(1000, 200, 100), Is.EqualTo((-100d, 900d)));
        Assert.That(OHsTimelineViewport.GetCenteredOffset(TimeSpan.FromSeconds(seconds), TimeSpan.FromSeconds(10), 1000, 200), Is.EqualTo(offset));
        Assert.That(OHsTimelineViewport.GetPositionAt(100, offset, 1000, TimeSpan.FromSeconds(10)), Is.EqualTo(TimeSpan.FromSeconds(seconds)));
    }

    [Test]
    public void DynamicBoundsAndDraggingPreserveDirectionAndClamp()
    {
        Assert.That(OHsTimelineViewport.GetHorizontalBounds(1000, 200, 0), Is.EqualTo((0d, 800d)));
        Assert.That(OHsTimelineViewport.GetDragOffset(400, 50, 80, -100, 900), Is.EqualTo(370));
        Assert.That(OHsTimelineViewport.GetDragOffset(400, 50, 20, -100, 900), Is.EqualTo(430));
        Assert.That(OHsTimelineViewport.GetDragOffset(400, 0, 1000, -100, 900), Is.EqualTo(-100));
        Assert.That(OHsTimelineViewport.GetDragOffset(400, 0, -1000, -100, 900), Is.EqualTo(900));
    }

    [TestCase(0)]
    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    public void InvalidWidthDoesNotProduceScrollOrSeek(double width)
    {
        Assert.That(OHsTimelineViewport.GetHorizontalBounds(width, 200, 100), Is.EqualTo((0d, 0d)));
        Assert.That(OHsTimelineViewport.GetCenteredOffset(TimeSpan.Zero, TimeSpan.FromSeconds(10), width, 200), Is.Zero);
        Assert.That(OHsTimelineViewport.GetPositionAt(100, 0, width, TimeSpan.FromSeconds(10)), Is.Null);
    }
}