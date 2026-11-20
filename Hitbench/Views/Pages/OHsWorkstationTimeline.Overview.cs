using Hitbench.Resources.Helpers;

namespace Hitbench.Views.Pages;

public partial class OHsWorkstationTimeline
{
    private bool overviewDragging;
    private bool overviewThumbDragging;
    private bool overviewInspected;
    private TimeSpan overviewInspectionPosition;
    private double overviewInspectionFraction;

    private bool IsOverviewInspectionActive => overviewInspected && viewModel is not null &&
        !viewModel.IsPlaying && viewModel.Position == overviewInspectionPosition;

    public void PanOverviewTo(double offset)
    {
        if (deactivationStarted || !viewModel.CanPlay || !double.IsFinite(offset) || TimelineContentWidth <= 0 || TimelineViewportWidth <= 0) return;
        var target = Math.Clamp(offset, MinimumHorizontalOffset, ScrollableWidth);
        hasPendingZoomAnchor = false;
        if (overviewThumbDragging && viewModel.IsStaticMarker)
        {
            var halfViewport = TimelineViewportWidth / 2;
            target = Math.Clamp(target, -halfViewport, TimelineContentWidth - halfViewport);
            overviewInspected = false;
            inspectingPreservedNotes = false;
            ScrollToHorizontalOffset(target);
            SeekViewportPosition(halfViewport, target);
            return;
        }

        overviewInspected = !viewModel.IsPlaying;
        overviewInspectionPosition = viewModel.Position;
        overviewInspectionFraction = (target + TimelineViewportWidth / 2) / TimelineContentWidth;
        ScrollToHorizontalOffset(target);
    }

    public void BeginOverviewNavigation(bool fromViewportThumb = false)
    {
        if (deactivationStarted || !viewModel.CanPlay) return;
        overviewDragging = true;
        overviewThumbDragging = fromViewportThumb;
        viewModel.ScrollWithMarker = false;
    }

    public void EndOverviewNavigation()
    {
        if (!overviewDragging) return;
        overviewDragging = false;
        var staticThumbDrag = overviewThumbDragging && viewModel.IsStaticMarker;
        overviewThumbDragging = false;
        if (deactivationStarted) return;
        if (staticThumbDrag && !overviewInspected)
        {
            CenterPlaybackPosition();
            return;
        }
        if (viewModel.IsPlaying) FollowPlaybackPosition();
    }

    public void PreparePlaybackStart(TimeSpan position)
    {
        ResetOverviewNavigation();
        if (deactivationStarted || !viewModel.CanPlay || viewModel.Waveform is not { Duration: var duration } || duration <= TimeSpan.Zero) return;
        if (viewModel.IsStaticMarker)
            ScrollToHorizontalOffset(OHsTimelineViewport.GetCenteredOffset(position, duration, TimelineContentWidth, TimelineViewportWidth));
        else if (viewModel.ScrollWithMarker)
            ScrollToHorizontalOffset(Math.Clamp(position.TotalSeconds / duration.TotalSeconds, 0, 1) * TimelineContentWidth);
        UpdateLayout();
    }

    private void ResetOverviewNavigation()
    {
        overviewDragging = false;
        overviewThumbDragging = false;
        overviewInspected = false;
    }

    private bool RestoreOverviewInspection()
    {
        if (!IsOverviewInspectionActive) { overviewInspected = false; return false; }
        ScrollToHorizontalOffset(overviewInspectionFraction * TimelineContentWidth - TimelineViewportWidth / 2);
        return true;
    }
}
