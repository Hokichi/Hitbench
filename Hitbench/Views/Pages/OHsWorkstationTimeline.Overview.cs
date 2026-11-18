using Hitbench.Resources.Helpers;

namespace Hitbench.Views.Pages;

public partial class OHsWorkstationTimeline
{
    private bool overviewDragging;
    private bool overviewInspected;
    private TimeSpan overviewInspectionPosition;
    private double overviewInspectionFraction;

    private bool IsOverviewInspectionActive => overviewInspected && viewModel is not null &&
        !viewModel.IsPlaying && viewModel.Position == overviewInspectionPosition;

    public void PanOverviewTo(double offset)
    {
        if (deactivationStarted || !viewModel.CanPlay || !double.IsFinite(offset) || TimelineContentWidth <= 0 || TimelineViewportWidth <= 0) return;
        var target = Math.Clamp(offset, MinimumHorizontalOffset, ScrollableWidth);
        overviewInspected = !viewModel.IsPlaying;
        overviewInspectionPosition = viewModel.Position;
        overviewInspectionFraction = (target + TimelineViewportWidth / 2) / TimelineContentWidth;
        hasPendingZoomAnchor = false;
        ScrollToHorizontalOffset(target);
    }

    public void BeginOverviewNavigation()
    {
        if (deactivationStarted || !viewModel.CanPlay) return;
        overviewDragging = true;
        viewModel.ScrollWithMarker = false;
    }

    public void EndOverviewNavigation()
    {
        if (!overviewDragging) return;
        overviewDragging = false;
        if (!deactivationStarted && viewModel.IsPlaying) FollowPlaybackPosition();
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
        overviewInspected = false;
    }

    private bool RestoreOverviewInspection()
    {
        if (!IsOverviewInspectionActive) { overviewInspected = false; return false; }
        ScrollToHorizontalOffset(overviewInspectionFraction * TimelineContentWidth - TimelineViewportWidth / 2);
        return true;
    }
}
