using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Hitbench.Core.Entities;
using Hitbench.Resources.Helpers;

namespace Hitbench.Resources.CustomControls;

[TemplatePart(Name = "PART_OverviewSurface", Type = typeof(FrameworkElement))]
[TemplatePart(Name = "PART_ViewportThumb", Type = typeof(Thumb))]
[TemplatePart(Name = "PART_Waveform", Type = typeof(WaveformView))]
public sealed class OHsWaveformOverview : Slider
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(nameof(Data), typeof(WaveformData), typeof(OHsWaveformOverview), new PropertyMetadata(null, OnGeometryChanged));
    public static readonly DependencyProperty ControlPointTimestampsProperty = DependencyProperty.Register(nameof(ControlPointTimestamps), typeof(IReadOnlyList<int>), typeof(OHsWaveformOverview));
    public static readonly DependencyProperty PositionProperty = DependencyProperty.Register(nameof(Position), typeof(TimeSpan), typeof(OHsWaveformOverview), new PropertyMetadata(TimeSpan.Zero));
    public static readonly DependencyProperty TimelineContentWidthProperty = DependencyProperty.Register(nameof(TimelineContentWidth), typeof(double), typeof(OHsWaveformOverview), new PropertyMetadata(0d, OnGeometryChanged));
    public static readonly DependencyProperty TimelineViewportWidthProperty = DependencyProperty.Register(nameof(TimelineViewportWidth), typeof(double), typeof(OHsWaveformOverview), new PropertyMetadata(0d, OnGeometryChanged));
    public static readonly DependencyProperty HorizontalOffsetProperty = DependencyProperty.Register(nameof(HorizontalOffset), typeof(double), typeof(OHsWaveformOverview), new PropertyMetadata(0d, (d, _) => ((OHsWaveformOverview)d).Refresh(false)));
    private static readonly DependencyPropertyKey VisibleRegionLeftPropertyKey = DependencyProperty.RegisterReadOnly(nameof(VisibleRegionLeft), typeof(double), typeof(OHsWaveformOverview), new PropertyMetadata(0d));
    private static readonly DependencyPropertyKey VisibleRegionWidthPropertyKey = DependencyProperty.RegisterReadOnly(nameof(VisibleRegionWidth), typeof(double), typeof(OHsWaveformOverview), new PropertyMetadata(0d));
    private static readonly DependencyPropertyKey IsOverviewDraggingPropertyKey = DependencyProperty.RegisterReadOnly(nameof(IsOverviewDragging), typeof(bool), typeof(OHsWaveformOverview), new PropertyMetadata(false));
    private static readonly DependencyPropertyKey CanNavigatePropertyKey = DependencyProperty.RegisterReadOnly(nameof(CanNavigate), typeof(bool), typeof(OHsWaveformOverview), new PropertyMetadata(false));
    public static readonly DependencyProperty VisibleRegionLeftProperty = VisibleRegionLeftPropertyKey.DependencyProperty;
    public static readonly DependencyProperty VisibleRegionWidthProperty = VisibleRegionWidthPropertyKey.DependencyProperty;
    public static readonly DependencyProperty IsOverviewDraggingProperty = IsOverviewDraggingPropertyKey.DependencyProperty;
    public static readonly DependencyProperty CanNavigateProperty = CanNavigatePropertyKey.DependencyProperty;
    public WaveformData? Data { get => (WaveformData?)GetValue(DataProperty); set => SetValue(DataProperty, value); }
    public IReadOnlyList<int>? ControlPointTimestamps { get => (IReadOnlyList<int>?)GetValue(ControlPointTimestampsProperty); set => SetValue(ControlPointTimestampsProperty, value); }
    public TimeSpan Position { get => (TimeSpan)GetValue(PositionProperty); set => SetValue(PositionProperty, value); }
    public double TimelineContentWidth { get => (double)GetValue(TimelineContentWidthProperty); set => SetValue(TimelineContentWidthProperty, value); }
    public double TimelineViewportWidth { get => (double)GetValue(TimelineViewportWidthProperty); set => SetValue(TimelineViewportWidthProperty, value); }
    public double HorizontalOffset { get => (double)GetValue(HorizontalOffsetProperty); set => SetValue(HorizontalOffsetProperty, value); }
    public double VisibleRegionLeft => (double)GetValue(VisibleRegionLeftProperty);
    public double VisibleRegionWidth => (double)GetValue(VisibleRegionWidthProperty);
    public bool IsOverviewDragging => (bool)GetValue(IsOverviewDraggingProperty);
    internal bool IsViewportThumbDragging { get; private set; }
    public bool CanNavigate => (bool)GetValue(CanNavigateProperty);
    public event RoutedPropertyChangedEventHandler<double>? ViewportOffsetRequested;
    public event EventHandler? NavigationStarted;
    public event EventHandler? NavigationCompleted;
    private FrameworkElement? surface;
    private Thumb? thumb;
    private bool synchronizing;
    private double initialPointer, initialOffset;

    public OHsWaveformOverview()
    {
        Unloaded += (_, _) => CancelNavigation();
        IsEnabledChanged += (_, _) => { if (!IsEnabled) CancelNavigation(); };
    }

    protected override bool IsEnabledCore => base.IsEnabledCore && CanNavigate;

    private static void OnGeometryChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((OHsWaveformOverview)d).Refresh(true);

    private void Refresh(bool geometryChanged)
    {
        if (geometryChanged) CancelNavigation();
        var width = surface?.ActualWidth ?? 0;
        var valid = Data is { Peaks.Count: > 0, Duration: var duration } && duration > TimeSpan.Zero &&
            double.IsFinite(HorizontalOffset) && double.IsFinite(width) && width > 0 &&
            double.IsFinite(TimelineContentWidth) && TimelineContentWidth > 0 &&
            double.IsFinite(TimelineViewportWidth) && TimelineViewportWidth > 0;
        var bounds = valid ? OHsTimelineViewport.GetOverviewBounds(HorizontalOffset, TimelineViewportWidth, TimelineContentWidth, width) : (0d, 0d);
        SetValue(VisibleRegionLeftPropertyKey, bounds.Item1);
        SetValue(VisibleRegionWidthPropertyKey, bounds.Item2);
        SetValue(CanNavigatePropertyKey, valid && Maximum > Minimum);
        CoerceValue(IsEnabledProperty);
        synchronizing = true;
        try
        {
            SetCurrentValue(ValueProperty, double.IsFinite(HorizontalOffset) ? Math.Clamp(HorizontalOffset, Minimum, Maximum) : Minimum);
            SetCurrentValue(SmallChangeProperty, valid ? TimelineViewportWidth / 10 : 0);
            SetCurrentValue(LargeChangeProperty, valid ? TimelineViewportWidth : 0);
        }
        finally { synchronizing = false; }
    }

    protected override void OnValueChanged(double oldValue, double newValue)
    {
        base.OnValueChanged(oldValue, newValue);
        if (!synchronizing && IsEnabled && CanNavigate && newValue != Math.Clamp(HorizontalOffset, Minimum, Maximum))
            ViewportOffsetRequested?.Invoke(this, new RoutedPropertyChangedEventArgs<double>(oldValue, newValue));
    }

    protected override void OnMinimumChanged(double oldMinimum, double newMinimum)
    {
        synchronizing = true;
        try { base.OnMinimumChanged(oldMinimum, newMinimum); }
        finally { synchronizing = false; }
        Refresh(true);
    }
    protected override void OnMaximumChanged(double oldMaximum, double newMaximum)
    {
        synchronizing = true;
        try { base.OnMaximumChanged(oldMaximum, newMaximum); }
        finally { synchronizing = false; }
        Refresh(true);
    }

    public override void OnApplyTemplate()
    {
        CancelNavigation();
        if (surface is not null) surface.SizeChanged -= OnSurfaceSizeChanged;
        if (thumb is not null)
        {
            thumb.DragStarted -= OnDragStarted; thumb.DragDelta -= OnDragDelta; thumb.DragCompleted -= OnDragCompleted;
        }
        base.OnApplyTemplate();
        surface = GetTemplateChild("PART_OverviewSurface") as FrameworkElement;
        thumb = GetTemplateChild("PART_ViewportThumb") as Thumb;
        if (surface is not null) surface.SizeChanged += OnSurfaceSizeChanged;
        if (thumb is not null)
        {
            thumb.DragStarted += OnDragStarted; thumb.DragDelta += OnDragDelta; thumb.DragCompleted += OnDragCompleted;
        }
        Refresh(true);
    }

    private void OnSurfaceSizeChanged(object sender, SizeChangedEventArgs e) => Refresh(true);
    private double Pointer(MouseEventArgs e) => surface is null ? double.NaN : e.GetPosition(surface).X;
    private bool Contains(double x) => VisibleRegionWidth > 0 && x >= VisibleRegionLeft && x <= VisibleRegionLeft + VisibleRegionWidth;

    internal bool NavigateTo(double overviewX)
    {
        if (!IsEnabled || !CanNavigate || !double.IsFinite(overviewX)) return false;
        if (Contains(overviewX)) return true;
        var offset = OHsTimelineViewport.GetOverviewOffset(overviewX, surface!.ActualWidth, TimelineContentWidth, TimelineViewportWidth, Minimum, Maximum);
        if (offset is null) return false;
        SetCurrentValue(ValueProperty, offset.Value);
        return true;
    }

    internal bool BeginNavigation(double overviewX, bool fromViewportThumb = false)
    {
        if (!IsEnabled || !CanNavigate || !double.IsFinite(overviewX)) return false;
        if (IsOverviewDragging) return true;
        IsViewportThumbDragging = fromViewportThumb;
        SetValue(IsOverviewDraggingPropertyKey, true);
        NavigationStarted?.Invoke(this, EventArgs.Empty);
        if (!fromViewportThumb) NavigateTo(overviewX);
        initialPointer = overviewX; initialOffset = Value;
        return true;
    }

    internal void UpdateNavigation(double overviewX)
    {
        if (!IsOverviewDragging) return;
        if (!IsEnabled || !double.IsFinite(overviewX)) { CancelNavigation(); return; }
        if (OHsTimelineViewport.GetOverviewDragOffset(initialOffset, overviewX - initialPointer, surface!.ActualWidth, TimelineContentWidth, Minimum, Maximum) is { } offset)
            SetCurrentValue(ValueProperty, offset);
    }

    internal void EndNavigation()
    {
        if (!IsOverviewDragging) return;
        IsViewportThumbDragging = false;
        SetValue(IsOverviewDraggingPropertyKey, false);
        NavigationCompleted?.Invoke(this, EventArgs.Empty);
    }

    public void CancelNavigation()
    {
        EndNavigation();
        if (thumb?.IsDragging == true) thumb.CancelDrag();
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    internal bool HandleNavigationKey(Key key)
    {
        if (!IsEnabled || !CanNavigate) return false;
        double? target = key switch
        {
            Key.Left => Value - SmallChange, Key.Right => Value + SmallChange,
            Key.PageUp => Value - LargeChange, Key.PageDown => Value + LargeChange,
            Key.Home => Minimum, Key.End => Maximum, _ => null
        };
        if (target is null) return false;
        SetCurrentValue(ValueProperty, Math.Clamp(target.Value, Minimum, Maximum));
        return true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.None && HandleNavigationKey(e.Key)) e.Handled = true;
        else base.OnKeyDown(e);
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        if (!IsEnabled || !CanNavigate) return;
        Focus();
        if (thumb?.IsMouseOver == true) return;
        if (BeginNavigation(Pointer(e)))
        {
            if (!CaptureMouse()) CancelNavigation();
            e.Handled = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!IsMouseCaptured || !IsOverviewDragging) return;
        if (e.LeftButton == MouseButtonState.Pressed) UpdateNavigation(Pointer(e)); else CancelNavigation();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!IsMouseCaptured) return;
        UpdateNavigation(Pointer(e)); CancelNavigation(); e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (!IsMouseCaptureWithin) EndNavigation();
    }

    private void OnDragStarted(object sender, DragStartedEventArgs e) { BeginNavigation(surface is null ? double.NaN : Mouse.GetPosition(surface).X, fromViewportThumb: true); e.Handled = true; }
    private void OnDragDelta(object sender, DragDeltaEventArgs e) { UpdateNavigation(surface is null ? double.NaN : Mouse.GetPosition(surface).X); e.Handled = true; }
    private void OnDragCompleted(object sender, DragCompletedEventArgs e) { EndNavigation(); e.Handled = true; }
}
