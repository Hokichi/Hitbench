using Hitbench.Core.Entities;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Hitbench.Core.Constants;
using Hitbench.Resources.DataModels;
using Hitbench.Services;

namespace Hitbench.Resources.CustomControls;

public sealed partial class PianoRollView
{
    private readonly DrawingVisual contentVisual = new();
    private readonly DrawingVisual markerVisual = new();
    private readonly TranslateTransform markerTransform = new();
    private readonly RectangleGeometry markerClip = new();
    private bool contentDirty = true;
    internal long ContentBuildCount { get; private set; }
    protected override int VisualChildrenCount => base.VisualChildrenCount + 4;
    protected override Visual GetVisualChild(int index) => index < base.VisualChildrenCount ? base.GetVisualChild(index)
        : (index - base.VisualChildrenCount) switch
        { 0 => chromeVisual, 1 => contentHost, 2 => feedbackVisual, 3 => markerVisual, _ => throw new ArgumentOutOfRangeException(nameof(index)) };
    protected override Size MeasureOverride(Size constraint) => base.VisualChildrenCount > 0 ? base.MeasureOverride(constraint) : new Size();
    protected override Size ArrangeOverride(Size bounds) => base.VisualChildrenCount > 0 ? base.ArrangeOverride(bounds) : bounds;

    private void InitializeDrawing()
    {
        contentHost.Children.Add(contentVisual); contentHost.Clip = contentClip; contentVisual.Transform = contentTransform;
        AddVisualChild(chromeVisual); AddVisualChild(contentHost); AddVisualChild(feedbackVisual); AddVisualChild(markerVisual);
        markerVisual.Transform = markerTransform; markerVisual.Clip = markerClip;
    }
    private void InvalidateContent()
    {
        UpdatePlacementFeedback();
        retainedViewport.Invalidate();
        contentDirty = true;
        InvalidateVisual();
    }
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == HorizontalOffsetProperty)
        {
            RefreshPointerAfterViewportChange();
            UpdatePlacementFeedback();
            UpdateViewport();
            UpdateMarker();
            return;
        }
        if (e.Property == IsEnabledProperty && !IsEnabled) CancelInteraction();
        if (e.Property != PositionProperty && (e.Property == IsEnabledProperty ||
            e.Property.GetMetadata(GetType()) is FrameworkPropertyMetadata metadata && (metadata.AffectsRender || metadata.AffectsMeasure))) InvalidateContent();
    }
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    { base.OnDpiChanged(oldDpi, newDpi); InvalidateContent(); }
    internal void PrepareDrawing()
    {
        UpdateViewport();
        using (var dc = feedbackVisual.RenderOpen()) DrawFeedback(dc);
        if (contentDirty)
        {
            using (var dc = chromeVisual.RenderOpen()) DrawChrome(dc);
            using (var dc = contentVisual.RenderOpen()) DrawContent(dc);
            using (var dc = markerVisual.RenderOpen())
                dc.DrawLine(new Pen(SystemParameters.HighContrast ? SystemColors.WindowTextBrush : BrushOr(PlaybackMarkerBrush, "Brush.Playhead"), 1.5), new(0, 0), new(0, ActualHeight));
            contentDirty = false; ContentBuildCount++;
        }
        UpdateMarker();
    }
    protected override void OnRender(DrawingContext dc) { base.OnRender(dc); PrepareDrawing(); }
    internal double? PlaybackMarkerX => Duration > TimeSpan.Zero && ContentWidth > 0 && TimeViewportWidth > 0
        ? KeyColumnWidth + (IsPlaybackMarkerStatic ? TimeViewportWidth / 2 : Position.TotalMilliseconds / Duration.TotalMilliseconds * ContentWidth - HorizontalOffset) : null;
    private void UpdateMarker()
    {
        var x = PlaybackMarkerX ?? double.NaN;
        markerVisual.Opacity = double.IsFinite(x) && TimeViewportWidth > 0 && ActualHeight > 0 ? 1 : 0;
        markerTransform.X = double.IsFinite(x) ? x : 0;
        markerClip.Rect = new Rect(KeyColumnWidth - markerTransform.X, 0, TimeViewportWidth, Math.Max(0, ActualHeight));
    }
    private Brush BrushOr(Brush? value, string key) => value ?? TryFindResource(key) as Brush ?? SystemColors.WindowTextBrush;
    private void DrawChrome(DrawingContext dc)
    {
        dc.DrawRectangle(SystemParameters.HighContrast ? SystemColors.WindowBrush : BrushOr(Background, "Brush.Background.Deepened"), null, new Rect(RenderSize));
        if (ActualWidth <= KeyColumnWidth || ActualHeight <= 0 || LaneHeight <= 0 || !double.IsFinite(LaneHeight)) return;
        var hc = SystemParameters.HighContrast; var text = hc ? SystemColors.WindowTextBrush : BrushOr(Foreground, "Brush.Text.Primary");
        var marker = hc ? SystemColors.WindowTextBrush : BrushOr(MarkerBrush, Hitbench.Resources.Helpers.OHsTrackPalette.DefaultResourceKey);
        var selection = hc ? SystemColors.HighlightBrush : BrushOr(SelectionBrush, "Brush.Navy");
        var cue = hc ? SystemColors.HighlightTextBrush : BrushOr(SelectionCueBrush, "Brush.Node.SelectedOutline");
        var border = new Pen(hc ? SystemColors.WindowTextBrush : BrushOr(NodeBorderBrush, "Brush.Border.Default"), 1);
        var first = Math.Max(0, (int)Math.Floor(VerticalOffset / LaneHeight)); var last = Math.Min(107, (int)Math.Ceiling((VerticalOffset + ActualHeight) / LaneHeight));
        for (var row = first; row <= last; row++)
        {
            var name = InstrumentalKeys.GetName(107 - row); var y = row * LaneHeight - VerticalOffset;
            dc.DrawRectangle(hc ? SystemColors.WindowBrush : BrushOr(name.Contains('#') ? SharpKeyBrush : KeyBrush, name.Contains('#') ? "Brush.Background.Deepened" : "Brush.Background.Surface"), border, new Rect(0, y, KeyColumnWidth, LaneHeight));
            if (PlaceholderKey == name || PressedKey == name)
                dc.DrawRectangle(hc ? SystemColors.HighlightBrush : PressedKey == name ? BrushOr(PressedBrush, "Brush.Navy") : BrushOr(HoverBrush, "Brush.Background.Hover"), new Pen(hc ? SystemColors.HighlightTextBrush : text, 2), new Rect(1, y + 1, Math.Max(0, KeyColumnWidth - 2), Math.Max(0, LaneHeight - 2)));
            var label = new FormattedText(name, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(FontFamily, FontStyle, FontWeight, FontStretch), 11, hc && (PlaceholderKey == name || PressedKey == name) ? SystemColors.HighlightTextBrush : PressedKey == name ? BrushOr(null, "Brush.Text.OnAccent") : text, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(label, new Point(Math.Max(4, KeyColumnWidth - label.Width - 8), y + (LaneHeight - label.Height) / 2));
            dc.DrawLine(new Pen(hc ? SystemColors.WindowTextBrush : BrushOr(GridBrush, "Brush.Border.Subtle"), .5), new(KeyColumnWidth, y + LaneHeight), new(KeyColumnWidth + TimeViewportWidth, y + LaneHeight));
        }
    }
    private void DrawContent(DrawingContext dc)
    {
        if (ActualWidth <= KeyColumnWidth || ActualHeight <= 0 || LaneHeight <= 0 || !double.IsFinite(LaneHeight)) return;
        var hc = SystemParameters.HighContrast;
        var text = hc ? SystemColors.WindowTextBrush : BrushOr(Foreground, "Brush.Text.Primary");
        var marker = hc ? SystemColors.WindowTextBrush : BrushOr(MarkerBrush, Hitbench.Resources.Helpers.OHsTrackPalette.DefaultResourceKey);
        var selection = hc ? SystemColors.HighlightBrush : BrushOr(SelectionBrush, "Brush.Navy");
        var cue = hc ? SystemColors.HighlightTextBrush : BrushOr(SelectionCueBrush, "Brush.Node.SelectedOutline");
        var border = new Pen(hc ? SystemColors.WindowTextBrush : BrushOr(NodeBorderBrush, "Brush.Border.Default"), 1);
        dc.PushClip(new RectangleGeometry(new Rect(KeyColumnWidth + retainedViewport.Start, 0, retainedViewport.Width, ActualHeight)));
        dc.PushTransform(new TranslateTransform(KeyColumnWidth + retainedViewport.Start, 0)); dc.PushOpacity(.5);
        BeatGridDrawing.Draw(dc, this, UninheritedPoints, Subdivision, Duration.TotalMilliseconds, ContentWidth,
            retainedViewport.Origin + retainedViewport.Start, retainedViewport.Width, ActualHeight, false);
        dc.Pop(); dc.Pop();
        foreach (var note in Notes.OrderBy(note => IsRectangleGesture ? IsNoteVisuallySelected(note) : note.Id == SelectedNoteId))
        {
            var rect = RetainedBounds(GetNoteBounds(note)); if (rect.IsEmpty || !rect.IntersectsWith(new Rect(KeyColumnWidth + retainedViewport.Start, 0, retainedViewport.Width, ActualHeight)) || IsDragSourceHidden(note)) continue;
            var chosen = IsNoteVisuallySelected(note);
            if (!IsNoteEditable(note))
            {
                var lockedBorder = new Pen(hc ? SystemColors.WindowTextBrush : BrushOr(null, "Brush.Border.Subtle"), 1) { DashStyle = DashStyles.Dash };
                dc.PushOpacity(hc ? 1 : TryFindResource("Opacity.Disabled") is double opacity ? opacity : .4);
                OHsSampleNodeDrawing.Draw(dc, marker, lockedBorder, OHsSampleNodeDrawing.Inset(rect));
                dc.Pop();
            }
            else
            {
                OHsSampleNodeDrawing.Draw(dc, marker, chosen ? new Pen(cue, 2) : border, OHsSampleNodeDrawing.Inset(rect));
                if (note == pressedNote) OHsSampleNodeDrawing.Draw(dc, null, new Pen(chosen ? cue : hc ? SystemColors.HighlightTextBrush : BrushOr(PressedBrush, "Brush.Navy.Pressed"), 2), OHsSampleNodeDrawing.Inset(rect));
            }
        }
        dc.Pop();
    }
    private void DrawFeedback(DrawingContext dc)
    {
        if (ActualWidth <= KeyColumnWidth || ActualHeight <= 0 || LaneHeight <= 0 || !double.IsFinite(LaneHeight)) return;
        var hc = SystemParameters.HighContrast;
        var marker = hc ? SystemColors.WindowTextBrush : BrushOr(MarkerBrush, Hitbench.Resources.Helpers.OHsTrackPalette.DefaultResourceKey);
        var selection = hc ? SystemColors.HighlightBrush : BrushOr(SelectionBrush, "Brush.Navy");
        var cue = hc ? SystemColors.WindowTextBrush : BrushOr(SelectionCueBrush, "Brush.Node.SelectedOutline");
        var outline = new Pen(cue, 2);
        dc.PushClip(new RectangleGeometry(new Rect(KeyColumnWidth, 0, TimeViewportWidth, ActualHeight)));
        if (IsRectangleGesture) dc.DrawRectangle(null, new Pen(selection, 1), SelectionViewportBounds);
        if (IsNoteDragActive)
        {
            foreach (var note in DropSilhouetteNotes)
            {
                var bounds = GetNoteBounds(note);
                if (bounds.IsEmpty) continue;
                bounds = OHsSampleNodeDrawing.Inset(bounds);
                if (!hc) dc.PushOpacity(TryFindResource("Opacity.Disabled") is double opacity ? opacity : .4);
                OHsSampleNodeDrawing.Draw(dc, hc ? SystemColors.WindowBrush : marker, null, bounds);
                if (!hc) dc.Pop();
                OHsSampleNodeDrawing.Draw(dc, null, outline, bounds);
            }
            var ghostOutline = hc ? new Pen(SystemColors.WindowBrush, 2) : outline;
            foreach (var sourceBounds in dragGhostBounds)
            {
                if (sourceBounds.IsEmpty) continue;
                var bounds = sourceBounds;
                bounds.Offset(pointerLast.X, pointerLast.Y);
                OHsSampleNodeDrawing.Draw(dc, marker, ghostOutline, OHsSampleNodeDrawing.Inset(bounds));
            }
        }
        if (placementTimestamp is { } timestamp && hover is { } cell)
        {
            var bounds = GetNoteBounds(new(Guid.Empty, cell.Key, timestamp));
            if (!bounds.IsEmpty) OHsSampleNodeDrawing.Draw(dc, marker,
                hc ? new Pen(SystemColors.HighlightTextBrush, 2) : outline, OHsSampleNodeDrawing.Inset(bounds));
        }
        dc.Pop();
    }
}
