using Hitbench.Core.Constants;
using Hitbench.Resources.DataModels;
using Hitbench.Resources.Helpers;
using Hitbench.Services;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace Hitbench.Resources.CustomControls;

public sealed partial class PianoRollView
{
    private Point selectionOrigin;
    private HashSet<Guid> regionSelection = [];
    private DispatcherTimer? selectionTimer;
    private long selectionTick;
    private bool IsRectangleGesture => pointerInteraction && dragging && pressedNote is null && !IsAdditionMode && !pointerModifiers.HasFlag(ModifierKeys.Control);
    internal bool IsRegionAutoScrollActive => selectionTimer?.IsEnabled == true;

    internal bool IsNoteVisuallySelected(InstrumentalNoteSnapshot note) =>
        IsRectangleGesture ? regionSelection.Contains(note.Id) : SelectedNoteIds.Contains(note.Id) || note.Id == SelectedNoteId;

    private Point SelectionContentPoint(Point point) => new(Math.Clamp(point.X - KeyColumnWidth, 0, TimeViewportWidth) + HorizontalOffset,
        Math.Clamp(point.Y, 0, Math.Max(0, ActualHeight)) + VerticalOffset);

    private Rect SelectionContentBounds => new(selectionOrigin, SelectionContentPoint(pointerLast));

    private Rect SelectionViewportBounds
    {
        get { var bounds = SelectionContentBounds; bounds.Offset(KeyColumnWidth - HorizontalOffset, -VerticalOffset); return bounds; }
    }

    private void RefreshRegionSelection()
    {
        if (!IsRectangleGesture) return;
        var rectangle = SelectionContentBounds;
        var next = new HashSet<Guid>();
        foreach (var note in Notes)
        {
            if (!IsNoteEditable(note)) continue;
            var bounds = GetNoteBounds(note);
            if (bounds.IsEmpty) continue;
            bounds.Offset(HorizontalOffset - KeyColumnWidth, VerticalOffset);
            if (bounds.IntersectsWith(rectangle)) next.Add(note.Id);
        }
        if (regionSelection.SetEquals(next)) return;
        regionSelection = next;
        contentDirty = true;
    }

    private InstrumentalNoteSnapshot? FindActiveCellNote()
    {
        if (BeatGridCalculator.GetContainingInterval(UninheritedPoints, Subdivision, activeMs,
            Duration.TotalMilliseconds) is not { } interval) return null;
        var active = InstrumentalKeys.GetName(activeKey);
        var start = Math.Round(interval.StartMilliseconds, MidpointRounding.AwayFromZero);
        var next = interval.EndMilliseconds < Duration.TotalMilliseconds
            ? Math.Round(interval.EndMilliseconds, MidpointRounding.AwayFromZero) : double.NaN;
        InstrumentalNoteSnapshot? earliest = null;
        foreach (var note in Notes)
        {
            if (note.Key != active || !IsNoteEditable(note)) continue;
            if (note.Timestamp == start) return note;
            if (note.Timestamp >= interval.StartMilliseconds && note.Timestamp < interval.EndMilliseconds &&
                note.Timestamp != next && (earliest is null || note.Timestamp < earliest.Timestamp))
                earliest = note;
        }
        return earliest;
    }

    private void UpdateSelectionScroll()
    {
        if (!IsRectangleGesture || !CanEdit || !IsEnabled || !double.IsFinite(pointerLast.X) || !double.IsFinite(pointerLast.Y))
        { selectionTimer?.Stop(); return; }
        var dx = SelectionAutoScroll.GetDelta(pointerLast.X, KeyColumnWidth, KeyColumnWidth + TimeViewportWidth, TimeSpan.FromMilliseconds(16));
        var dy = SelectionAutoScroll.GetDelta(pointerLast.Y, 0, ActualHeight, TimeSpan.FromMilliseconds(16));
        if (dx == 0 && dy == 0) { selectionTimer?.Stop(); return; }
        if (selectionTimer is null)
        {
            selectionTimer = new DispatcherTimer(DispatcherPriority.Input, Dispatcher) { Interval = TimeSpan.FromMilliseconds(16) };
            selectionTimer.Tick += (_, _) => { var now = Stopwatch.GetTimestamp(); AdvanceRegionSelection(Stopwatch.GetElapsedTime(selectionTick, now)); selectionTick = now; };
        }
        if (!selectionTimer.IsEnabled) { selectionTick = Stopwatch.GetTimestamp(); selectionTimer.Start(); }
    }

    internal void AdvanceRegionSelection(TimeSpan elapsed)
    {
        if (!IsRectangleGesture || !CanEdit || !IsEnabled) { selectionTimer?.Stop(); return; }
        var x = Math.Clamp(HorizontalOffset + SelectionAutoScroll.GetDelta(pointerLast.X, KeyColumnWidth, KeyColumnWidth + TimeViewportWidth, elapsed), HorizontalBounds.Minimum, HorizontalBounds.Maximum);
        var y = Math.Clamp(VerticalOffset + SelectionAutoScroll.GetDelta(pointerLast.Y, 0, ActualHeight, elapsed), 0, MaximumVerticalOffset);
        if (x == HorizontalOffset && y == VerticalOffset) { selectionTimer?.Stop(); return; }
        SetCurrentValue(HorizontalOffsetProperty, x);
        SetCurrentValue(VerticalOffsetProperty, y);
        InvalidateContent();
    }
}