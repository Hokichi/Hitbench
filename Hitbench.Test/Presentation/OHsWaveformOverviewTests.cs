using Hitbench.Core.Entities;
using Hitbench.Resources.CustomControls;
using Hitbench.Resources.Helpers;
using Hitbench.Views.Shell;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA), NonParallelizable]
public sealed class OHsWaveformOverviewTests
{
    [SetUp]
    public void Setup() => new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();

    private static OHsWaveformOverview Create(object? context = null)
    {
        var header = new OHsShellHeader
        {
            DataContext = context,
            IsWorkstationVisible = true,
            CanNavigateOverview = true,
            Data = new WaveformData(TimeSpan.FromSeconds(10), [.2f, .8f]),
            TimelineContentWidth = 1000,
            TimelineViewportWidth = 200,
            HorizontalOffset = 400,
            MaximumOverviewOffset = 800
        };
        var overview = (OHsWaveformOverview)header.FindName("PlaybackOverview");
        UiTestPump.Layout(overview, 500, 40);
        return overview;
    }

    private static double SurfaceWidth(OHsWaveformOverview control) => ((FrameworkElement)control.Template.FindName("PART_OverviewSurface", control)).ActualWidth;

    [Test]
    public void SelectedRegionInteriorReceivesThumbInput()
    {
        var control = Create();
        System.Windows.Media.Visual root = control;
        while (System.Windows.Media.VisualTreeHelper.GetParent(root) is System.Windows.Media.Visual parent) root = parent;
        using var source = new InMemoryPresentationSource { RootVisual = root };
        UiTestPump.Layout((FrameworkElement)root, 900, 56);
        var surface = (FrameworkElement)control.Template.FindName("PART_OverviewSurface", control);
        var thumb = (Thumb)control.Template.FindName("PART_ViewportThumb", control);
        var point = surface.TranslatePoint(new Point(surface.ActualWidth * .5, surface.ActualHeight / 2), control);
        var hit = control.InputHitTest(point) as DependencyObject;
        Assert.That(hit is not null && (ReferenceEquals(hit, thumb) || thumb.IsAncestorOf(hit)), Is.True,
            $"Hit: {hit?.GetType().Name ?? "none"}; overview visible: {control.IsVisible}; thumb visible: {thumb.IsVisible}");
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ResizeCursorAndDragRespectSongBoundsAndZoomLimits(bool left)
    {
        var control = Create();
        control.TimelineContentWidth = 6400;
        control.Maximum = 6200;
        control.HorizontalOffset = 1600;
        var width = SurfaceWidth(control);
        var start = control.VisibleRegionLeft;
        var span = control.VisibleRegionWidth;
        var edge = left ? start : start + span;
        var anchor = (left ? start + span : start) / width;
        Assert.That(control.GetResizeCursor(edge), Is.SameAs(Cursors.SizeWE));
        Assert.That(control.GetResizeCursor(start + span / 2), Is.Null);
        var requests = new List<(int ZoomFactor, double ViewportStartFraction)>();
        control.ViewportResizeRequested += (_, request) => requests.Add(request);
        control.ViewportOffsetRequested += (_, _) => Assert.Fail("Resize requested pan.");
        Assert.That(control.BeginNavigation(edge, fromViewportThumb: true), Is.True);
        control.UpdateNavigation(edge + (left ? -width : width));
        control.TimelineContentWidth = 1600;
        control.UpdateNavigation(edge + (left ? width : -width));
        control.UpdateNavigation(edge);
        control.EndNavigation();
        Assert.That(requests.Select(request => request.ZoomFactor), Is.EqualTo(new[] { 8, 128, 32 }));
        foreach (var request in requests)
            Assert.That(request.ViewportStartFraction + (left ? 1d / request.ZoomFactor : 0), Is.EqualTo(anchor).Within(1e-9));

        control.TimelineContentWidth = 6400;
        control.HorizontalOffset = 0;
        Assert.That(control.GetResizeCursor(0), Is.Null);
        Assert.That(control.GetResizeCursor(control.VisibleRegionWidth), Is.SameAs(Cursors.SizeWE));
        control.HorizontalOffset = 6200;
        Assert.That(control.GetResizeCursor(width), Is.Null);
        Assert.That(control.GetResizeCursor(control.VisibleRegionLeft), Is.SameAs(Cursors.SizeWE));
        control.IsEnabled = false;
        Assert.That(control.GetResizeCursor(control.VisibleRegionLeft), Is.Null);
    }

    [Test]
    public void ResizeCursorOnlyAppearsWhenAnIntegerZoomStepCanMoveTheEdge()
    {
        var control = Create();
        control.TimelineContentWidth = 25600;
        control.Maximum = 25400;
        control.HorizontalOffset = 201;
        var edge = control.VisibleRegionLeft;
        Assert.That(control.GetResizeCursor(edge), Is.SameAs(Cursors.SizeWE));
        control.HorizontalOffset = 1;
        Assert.That(control.GetResizeCursor(control.VisibleRegionLeft), Is.Null);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ResizeKeepsAnOppositeClippedEdgeAtTheSongBoundary(bool atEnd)
    {
        var control = Create();
        control.TimelineContentWidth = 6400;
        control.Minimum = -100;
        control.Maximum = 6300;
        control.HorizontalOffset = atEnd ? 6300 : -100;
        var width = SurfaceWidth(control);
        var edge = atEnd ? control.VisibleRegionLeft : control.VisibleRegionWidth;
        Assert.That(control.GetResizeCursor(edge), Is.SameAs(Cursors.SizeWE));
        Assert.That(control.GetResizeCursor(atEnd ? width : 0), Is.Null);
        (int ZoomFactor, double ViewportStartFraction)? request = null;
        control.ViewportResizeRequested += (_, next) => request = next;
        control.BeginNavigation(edge, fromViewportThumb: true);
        control.UpdateNavigation(edge + (atEnd ? -width : width));
        Assert.That(request.HasValue, Is.True);
        Assert.That(request!.Value.ZoomFactor, Is.EqualTo(8));
        Assert.That(request.Value.ViewportStartFraction, Is.EqualTo(atEnd ? 1 - 1d / 16 : -1d / 16).Within(1e-9));
        control.CancelNavigation();
        Assert.That(control.IsOverviewDragging, Is.False);
    }

    [Test]
    public void BoundsAndPresentationChangesDoNotRequestNavigation()
    {
        var control = Create(); var requests = 0;
        control.ViewportOffsetRequested += (_, _) => requests++;
        control.Maximum = 300; control.Minimum = 100;
        Assert.That(control.Value, Is.EqualTo(300));
        control.HorizontalOffset = 200;
        Assert.That(control.Value, Is.EqualTo(200)); Assert.That(requests, Is.Zero);
    }

    [Test]
    public void ClickAndDragNavigateWithoutSeekingAndPreserveGrabPosition()
    {
        var control = Create(); var requests = new List<double>();
        control.ViewportOffsetRequested += (_, e) => requests.Add(e.NewValue);
        var width = SurfaceWidth(control);
        Assert.That(control.BeginNavigation(width * .45), Is.True);
        control.UpdateNavigation(width * .65); control.EndNavigation();
        Assert.That(requests.Single(), Is.EqualTo(600).Within(.001));
        control.HorizontalOffset = 400;
        Assert.That(control.NavigateTo(width * .8), Is.True);
        Assert.That(requests.Last(), Is.EqualTo(700).Within(.001));
        Assert.That(control.Position, Is.EqualTo(TimeSpan.Zero));
        control.Position = TimeSpan.FromSeconds(3); control.HorizontalOffset = 200;
        Assert.That(requests.Count, Is.EqualTo(2), "presentation updates are not pan requests");
    }

    [TestCase(Key.Left, 380)]
    [TestCase(Key.Right, 420)]
    [TestCase(Key.PageUp, 200)]
    [TestCase(Key.PageDown, 600)]
    [TestCase(Key.Home, 0)]
    [TestCase(Key.End, 800)]
    public void KeyboardPansWithinMeaningfulBounds(Key key, double target)
    {
        var control = Create(); double? request = null;
        control.ViewportOffsetRequested += (_, e) => request = e.NewValue;
        Assert.That(control.HandleNavigationKey(key), Is.True); Assert.That(request, Is.EqualTo(target));
    }

    [Test]
    public void NativeRangeAutomationUsesPanAndRejectsDisabledInput()
    {
        var control = Create(); var requests = new List<double>();
        control.ViewportOffsetRequested += (_, e) => requests.Add(e.NewValue);
        var provider = (IRangeValueProvider)UIElementAutomationPeer.CreatePeerForElement(control).GetPattern(PatternInterface.RangeValue);
        provider.SetValue(600); Assert.That(requests, Is.EqualTo(new[] { 600d }));
        control.IsEnabled = false;
        Assert.Throws<ElementNotEnabledException>(() => provider.SetValue(700));
        Assert.That(control.NavigateTo(100), Is.False); Assert.That(requests.Count, Is.EqualTo(1));
    }

    [Test]
    public void LifecycleCancellationIsIdempotentAndGeometryChangesCannotContinueOldDrag()
    {
        var control = Create(); var ended = 0; var requests = 0;
        control.NavigationCompleted += (_, _) => ended++; control.ViewportOffsetRequested += (_, _) => requests++;
        control.BeginNavigation(SurfaceWidth(control) * .45); control.TimelineContentWidth = 2000;
        control.UpdateNavigation(300); control.EndNavigation(); control.CancelNavigation();
        Assert.That(ended, Is.EqualTo(1)); Assert.That(requests, Is.Zero);
        control.BeginNavigation(0); control.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
        Assert.That(control.IsOverviewDragging, Is.False);
        control.Data = null;
        Assert.That(control.IsEnabled, Is.False); Assert.That(control.BeginNavigation(0), Is.False);
        Assert.That(control.VisibleRegionWidth, Is.Zero);
    }

    [TestCase("Dark")]
    [TestCase("Light")]
    public void ResourceContractsAndFullSongMappingSurviveThemeAndRtl(string theme)
    {
        Application.Current.Resources.MergedDictionaries[0] = new ResourceDictionary { Source = new Uri($"/Hitbench;component/Resources/Themes/{theme}.xaml", UriKind.Relative) };
        var control = Create(); control.FlowDirection = FlowDirection.RightToLeft;
        KeyboardNavigationPolicy.SetSuppressTabNavigation(control, true);
        UiControlContract.AssertStyle<OHsWaveformOverview>(control, "OHsShellOverviewStyle");
        UiControlContract.AssertTemplate(control, "OHsShellOverviewTemplate");
        var thumb = (Thumb)control.Template.FindName("PART_ViewportThumb", control);
        UiControlContract.AssertStyle<Thumb>(thumb, "OHsShellOverviewThumbStyle");
        Assert.That(control.IsTabStop, Is.False); Assert.That(thumb.IsTabStop, Is.False);
        Assert.That(AutomationProperties.GetName(control), Is.EqualTo("Song overview"));
        Assert.That(control.FocusVisualStyle, Is.SameAs(control.FindResource("DefaultFocusVisualStyle")));
        var waveform = (WaveformView)control.Template.FindName("PART_Waveform", control);
        Assert.That(waveform.GetPositionAt(SurfaceWidth(control) / 2), Is.EqualTo(TimeSpan.FromSeconds(5)));
        control.Position = TimeSpan.FromSeconds(4);
        Assert.That(waveform.Position, Is.EqualTo(TimeSpan.FromSeconds(4))); Assert.That(waveform.Data, Is.SameAs(control.Data));
    }

    [Test]
    public void InheritedDataContextAndBindingsRemainIntactWithoutBindingErrors()
    {
        using var writer = new StringWriter();
        using var listener = new System.Diagnostics.TextWriterTraceListener(writer);
        var source = System.Diagnostics.PresentationTraceSources.DataBindingSource;
        var level = source.Switch.Level;
        source.Switch.Level = System.Diagnostics.SourceLevels.Error; source.Listeners.Add(listener);
        try
        {
            var context = new object();
            var control = Create(context);
            control.Position = TimeSpan.FromSeconds(7); control.HorizontalOffset = 300;
            UiTestPump.Layout(control, 500, 40);
            Assert.That(control.DataContext, Is.SameAs(context));
            listener.Flush(); Assert.That(writer.ToString(), Is.Empty);
        }
        finally { source.Listeners.Remove(listener); source.Switch.Level = level; }
    }

    [Test]
    public void CaptureLossAndTemplateReplacementCancelOnlyOnce()
    {
        var control = Create(); var completed = 0;
        control.NavigationCompleted += (_, _) => completed++;
        control.BeginNavigation(SurfaceWidth(control) * .45);
        control.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.LostMouseCaptureEvent });
        Assert.That(control.IsOverviewDragging, Is.False); Assert.That(completed, Is.EqualTo(1));
        control.BeginNavigation(SurfaceWidth(control) * .45);
        var template = control.Template; control.Template = null; control.Template = template;
        UiTestPump.Layout(control, 500, 40);
        Assert.That(control.IsOverviewDragging, Is.False); Assert.That(completed, Is.EqualTo(2));
    }
}