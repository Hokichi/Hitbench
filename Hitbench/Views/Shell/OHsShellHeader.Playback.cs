using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Hitbench.Core.Entities;

namespace Hitbench.Views.Shell;

public partial class OHsShellHeader
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(nameof(Data), typeof(WaveformData), typeof(OHsShellHeader));
    public static readonly DependencyProperty ControlPointTimestampsProperty = DependencyProperty.Register(nameof(ControlPointTimestamps), typeof(IReadOnlyList<int>), typeof(OHsShellHeader));
    public static readonly DependencyProperty PositionProperty = DependencyProperty.Register(nameof(Position), typeof(TimeSpan), typeof(OHsShellHeader), new PropertyMetadata(TimeSpan.Zero));
    public static readonly DependencyProperty CanNavigateOverviewProperty = DependencyProperty.Register(nameof(CanNavigateOverview), typeof(bool), typeof(OHsShellHeader), new PropertyMetadata(false));
    public static readonly DependencyProperty TimelineContentWidthProperty = DependencyProperty.Register(nameof(TimelineContentWidth), typeof(double), typeof(OHsShellHeader), new PropertyMetadata(0d));
    public static readonly DependencyProperty TimelineViewportWidthProperty = DependencyProperty.Register(nameof(TimelineViewportWidth), typeof(double), typeof(OHsShellHeader), new PropertyMetadata(0d));
    public static readonly DependencyProperty HorizontalOffsetProperty = DependencyProperty.Register(nameof(HorizontalOffset), typeof(double), typeof(OHsShellHeader), new PropertyMetadata(0d));
    public static readonly DependencyProperty MinimumOverviewOffsetProperty = DependencyProperty.Register(nameof(MinimumOverviewOffset), typeof(double), typeof(OHsShellHeader), new PropertyMetadata(0d));
    public static readonly DependencyProperty MaximumOverviewOffsetProperty = DependencyProperty.Register(nameof(MaximumOverviewOffset), typeof(double), typeof(OHsShellHeader), new PropertyMetadata(0d));
    public WaveformData? Data { get => (WaveformData?)GetValue(DataProperty); set => SetValue(DataProperty, value); }
    public IReadOnlyList<int>? ControlPointTimestamps { get => (IReadOnlyList<int>?)GetValue(ControlPointTimestampsProperty); set => SetValue(ControlPointTimestampsProperty, value); }
    public TimeSpan Position { get => (TimeSpan)GetValue(PositionProperty); set => SetValue(PositionProperty, value); }
    public bool CanNavigateOverview { get => (bool)GetValue(CanNavigateOverviewProperty); set => SetValue(CanNavigateOverviewProperty, value); }
    public double TimelineContentWidth { get => (double)GetValue(TimelineContentWidthProperty); set => SetValue(TimelineContentWidthProperty, value); }
    public double TimelineViewportWidth { get => (double)GetValue(TimelineViewportWidthProperty); set => SetValue(TimelineViewportWidthProperty, value); }
    public double HorizontalOffset { get => (double)GetValue(HorizontalOffsetProperty); set => SetValue(HorizontalOffsetProperty, value); }
    public double MinimumOverviewOffset { get => (double)GetValue(MinimumOverviewOffsetProperty); set => SetValue(MinimumOverviewOffsetProperty, value); }
    public double MaximumOverviewOffset { get => (double)GetValue(MaximumOverviewOffsetProperty); set => SetValue(MaximumOverviewOffsetProperty, value); }
    internal event EventHandler<(int ZoomFactor, double ViewportStartFraction)>? OverviewResizeRequested;
    internal bool IsViewportResizing => PlaybackOverview.IsViewportResizing;
    public event RoutedPropertyChangedEventHandler<double>? OverviewOffsetRequested;
    public event EventHandler? OverviewNavigationStarted;
    public event EventHandler? OverviewNavigationCompleted;
    internal bool IsViewportThumbDragging => PlaybackOverview.IsViewportThumbDragging;
    public void CancelOverviewNavigation() => PlaybackOverview.CancelNavigation();

    internal bool HandleOverviewNavigationKey(Key key, ModifierKeys modifiers, DependencyObject? origin)
    {
        if (modifiers != ModifierKeys.None || origin is not Visual visual ||
            (!ReferenceEquals(origin, PlaybackOverview) && !PlaybackOverview.IsAncestorOf(visual)) ||
            key is not (Key.Left or Key.Right or Key.PageUp or Key.PageDown or Key.Home or Key.End)) return false;
        PlaybackOverview.HandleNavigationKey(key);
        return true;
    }
}
