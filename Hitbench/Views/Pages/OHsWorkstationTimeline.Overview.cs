using Hitbench.Core.Constants;
using Hitbench.Resources.Helpers;

namespace Hitbench.Views.Pages;

public partial class OHsWorkstationTimeline
{
    private bool overviewDragging;
    private bool overviewThumbDragging;
    private bool overviewResizing;
    private bool hasPendingOverviewZoomAnchor;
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
        hasPendingOverviewZoomAnchor = false;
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

    internal void ResizeOverviewTo(int zoomFactor, double viewportStartFraction)
    {
        if (!overviewResizing || deactivationStarted || !viewModel.CanZoom || !double.IsFinite(viewportStartFraction) ||
            zoomFactor < WorkstationZoomLimits.Minimum ||
            zoomFactor > WorkstationZoomLimits.Maximum || zoomFactor == viewModel.ZoomFactor)
            return;

        zoomAnchorFraction = viewportStartFraction + .5 / zoomFactor;
        hasPendingZoomAnchor = true;
        hasPendingOverviewZoomAnchor = true;
        viewModel.SetZoom(zoomFactor);
    }

    public void BeginOverviewNavigation(bool fromViewportThumb = false, bool resizing = false)
    {
        if (deactivationStarted || !viewModel.CanPlay) return;
        overviewDragging = true;
        overviewThumbDragging = fromViewportThumb;
        overviewResizing = resizing;
        if (!resizing) viewModel.ScrollWithMarker = false;
    }

    public void EndOverviewNavigation()
    {
        if (!overviewDragging) return;
        overviewDragging = false;
        var staticThumbDrag = overviewThumbDragging && viewModel.IsStaticMarker;
        overviewThumbDragging = false;
        var resized = overviewResizing;
        overviewResizing = false;
        if (deactivationStarted || resized) return;
        if (staticThumbDrag && !overviewInspected)
        {
            CenterPlaybackPosition();
            return;
        }
        if (viewModel.IsPlaying) FollowPlaybackPosition();
    }

    public void PreparePlaybackStart(TimeSpan position)
    {
        if (overviewResizing || hasPendingOverviewZoomAnchor) return;
        ResetOverviewNavigation();
        if (deactivationStarted || !viewModel.CanPlay || viewModel.Waveform is not { Duration: var duration } || duration <= TimeSpan.Zero) return;
        if (viewModel.IsStaticMarker)
            ScrollToHorizontalOffset(OHsTimelineViewport.GetCenteredOffset(position, duration, TimelineContentWidth, TimelineViewportWidth));
        else if (viewModel.ScrollWithMarker)
            ScrollToHorizontalOffset(Math.Clamp(position.TotalSeconds / duration.TotalSeconds, 0, 1) * TimelineContentWidth);
        UpdateLayout();
    }

    internal void ResetOverviewNavigation()
    {
        overviewDragging = false;
        overviewThumbDragging = false;
        overviewResizing = false;
        if (hasPendingOverviewZoomAnchor) hasPendingZoomAnchor = false;
        hasPendingOverviewZoomAnchor = false;
        overviewInspected = false;
    }

    private bool RestoreOverviewInspection()
    {
        if (!IsOverviewInspectionActive) { overviewInspected = false; return false; }
        ScrollToHorizontalOffset(overviewInspectionFraction * TimelineContentWidth - TimelineViewportWidth / 2);
        return true;
    }
}
