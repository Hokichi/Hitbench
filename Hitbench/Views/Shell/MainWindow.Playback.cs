using System.Windows;
using System.Windows.Data;
using Hitbench.ViewModels.Shell;
using Hitbench.Views.Pages;
using Hitbench.Views.Shell;

namespace Hitbench;

public partial class MainWindow
{
    private WorkstationPage? headerPlaybackPage;
    private void BindHeaderPlayback(WorkstationPage? page)
    {
        var previous = headerPlaybackPage;
        headerPlaybackPage = null;
        ShellHeader.CancelOverviewNavigation();
        previous?.Timeline.ResetOverviewNavigation();
        foreach (var property in new[] { OHsShellHeader.DataProperty, OHsShellHeader.PositionProperty, OHsShellHeader.ControlPointTimestampsProperty,
            OHsShellHeader.CanNavigateOverviewProperty, OHsShellHeader.TimelineContentWidthProperty,
            OHsShellHeader.TimelineViewportWidthProperty, OHsShellHeader.HorizontalOffsetProperty,
            OHsShellHeader.MinimumOverviewOffsetProperty, OHsShellHeader.MaximumOverviewOffsetProperty })
            BindingOperations.ClearBinding(ShellHeader, property);
        ShellHeader.CanNavigateOverview = false;
        ShellHeader.Data = null; ShellHeader.Position = TimeSpan.Zero;
        ShellHeader.ControlPointTimestamps = null;
        ShellHeader.TimelineContentWidth = ShellHeader.TimelineViewportWidth = ShellHeader.HorizontalOffset = 0;
        ShellHeader.MinimumOverviewOffset = ShellHeader.MaximumOverviewOffset = 0;
        if (page?.DataContext is not WorkstationPageVM vm) return;
        headerPlaybackPage = page;
        void Bind(DependencyProperty property, object source, string path) =>
            ShellHeader.SetBinding(property, new Binding(path) { Source = source, Mode = BindingMode.OneWay });
        Bind(OHsShellHeader.DataProperty, vm, nameof(WorkstationPageVM.Waveform));
        Bind(OHsShellHeader.ControlPointTimestampsProperty, vm, nameof(WorkstationPageVM.ControlPointTimestamps));
        Bind(OHsShellHeader.PositionProperty, vm, nameof(WorkstationPageVM.DisplayPosition));
        Bind(OHsShellHeader.TimelineContentWidthProperty, page.Timeline, nameof(OHsWorkstationTimeline.TimelineContentWidth));
        Bind(OHsShellHeader.TimelineViewportWidthProperty, page.Timeline, nameof(OHsWorkstationTimeline.TimelineViewportWidth));
        Bind(OHsShellHeader.MinimumOverviewOffsetProperty, page.Timeline, nameof(OHsWorkstationTimeline.MinimumHorizontalOffset));
        Bind(OHsShellHeader.MaximumOverviewOffsetProperty, page.Timeline, nameof(OHsWorkstationTimeline.ScrollableWidth));
        Bind(OHsShellHeader.HorizontalOffsetProperty, page.Timeline, nameof(OHsWorkstationTimeline.TimelineHorizontalOffset));
        Bind(OHsShellHeader.CanNavigateOverviewProperty, vm, nameof(WorkstationPageVM.CanPlay));
    }

    private void OnHeaderOverviewResize(object? sender, (int ZoomFactor, double ViewportStartFraction) request) =>
        headerPlaybackPage?.Timeline.ResizeOverviewTo(request.ZoomFactor, request.ViewportStartFraction);

    private void OnHeaderOverviewOffset(object sender, RoutedPropertyChangedEventArgs<double> e) => headerPlaybackPage?.Timeline.PanOverviewTo(e.NewValue);
    private void OnHeaderOverviewNavigationStarted(object? sender, EventArgs e) =>
        headerPlaybackPage?.Timeline.BeginOverviewNavigation(ShellHeader.IsViewportThumbDragging, ShellHeader.IsViewportResizing);
    private void OnHeaderOverviewNavigationCompleted(object? sender, EventArgs e) => headerPlaybackPage?.Timeline.EndOverviewNavigation();
}
