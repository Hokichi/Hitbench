using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using Hitbench.Resources.DataModels;

namespace Hitbench.Views.Pages;

public partial class OHsControlPointLane
{
    public static readonly DependencyProperty SetPointCommandProperty = DependencyProperty.Register(nameof(SetPointCommand), typeof(ICommand), typeof(OHsControlPointLane));
    public ICommand? SetPointCommand { get => (ICommand?)GetValue(SetPointCommandProperty); set => SetValue(SetPointCommandProperty, value); }
    internal Action<bool, UIElement?>? PresentEditor { get; set; }
    internal bool IsEditorOpen { get; private set; }
    private Guid? editingPointId;
    private OHsControlPointZone? editorInvoker;
    private bool editorAwaitingPlacement;

    internal bool OpenEditor(Guid id)
    {
        if (PresentEditor is null && PresentationSource.FromVisual(this) is not HwndSource) return false;
        if (IsEditorOpen && editingPointId == id) return true;
        if (!IsMenuOwnerActive || State is not { CanEdit: true } state || state.Points.FirstOrDefault(p => p.Id == id) is not { } point ||
            BringPointIntoView(id) is not { } tag) return false;
        if (IsEditorOpen) DismissEditor(false);
        editingPointId = id; editorInvoker = tag; tag.IsEditing = true;
        Hitbench.Resources.Helpers.KeyboardNavigationPolicy.BindSuppressionScope(ValueEditor, this);
        ValueEditor.FlowDirection = FlowDirection;
        ValueEditor.SetPointCommand = SetPointCommand; ValueEditor.Context = state.Context; ValueEditor.Point = point;
        IsEditorOpen = true; editorAwaitingPlacement = true;
        UpdateEditorViewport();
        return IsEditorOpen;
    }

    internal void DismissEditor(bool restoreFocus = true)
    {
        if (!IsEditorOpen) return;
        var pointId = editingPointId;
        IsEditorOpen = false;
        ValueEditor.CommitPendingInput();
        var wasPresented = !editorAwaitingPlacement;
        editorAwaitingPlacement = false;
        var invoker = editorInvoker;
        if (invoker is not null) invoker.IsEditing = false;
        if (restoreFocus && pointId is { } id && State?.Points.Any(p => p.Id == id) == true)
            invoker = BringPointIntoView(id) ?? invoker;
        editorInvoker = null; editingPointId = null; ValueEditor.Clear();
        if (!restoreFocus && panel is not null) { panel.PinnedPointId = null; panel.InvalidateMeasure(); }
        if (PresentEditor is not null) { if (wasPresented) PresentEditor(false, invoker?.EditorPill); }
        else
        {
            EditorPopup.IsOpen = false; EditorPopup.PlacementTarget = null;
            if (restoreFocus && (invoker?.EditorPill is not { } pill ||
                !Hitbench.Resources.Helpers.WorkstationFocusPolicy.SelectTarget(pill))) RestoreTimelineFocus();
        }
    }

    private void RestoreTimelineFocus()
    {
        DependencyObject? current = this;
        while ((current = System.Windows.Media.VisualTreeHelper.GetParent(current)) is not null)
            if (current is OHsWorkstationTimeline timeline) { timeline.FocusTimeline(); return; }
        MoveFocus(new(FocusNavigationDirection.Previous));
    }

    private void RefreshEditor(ControlPointsSnapshot? previous)
    {
        if (!IsEditorOpen) return;
        var point = State?.Points.FirstOrDefault(p => p.Id == editingPointId);
        if (State?.CanEdit != true || State.Context != previous?.Context || point is null) { DismissEditor(false); return; }
        ValueEditor.Point = point;
    }
    private void OnEditorOpened(object sender, EventArgs e) => ValueEditor.FocusInitialInput();
    private void UpdateEditorViewport()
    {
        if (!IsEditorOpen || State?.Points.FirstOrDefault(p => p.Id == editingPointId) is not { } point) return;
        if (panel?.IsArrangeValid != true) return;
        if (FindRealizedTag(point.Id) is not { } currentTag) { DismissEditor(false); return; }
        if (editorInvoker != currentTag)
        {
            if (editorInvoker is not null) editorInvoker.IsEditing = false;
            editorInvoker = currentTag; currentTag.IsEditing = true;
        }
        var extent = GetExtents().FirstOrDefault(e => e.Id == point.Id);
        var left = extent?.Left ?? double.NaN;
        var width = extent?.Width ?? 0;
        if (!double.IsFinite(left) || ViewportWidth <= 0 || editorInvoker?.Point?.Id != editingPointId)
        { DismissEditor(false); return; }
        if (width > 0 && (left >= HorizontalOffset + ViewportWidth || left + width <= HorizontalOffset))
        { if (!editorAwaitingPlacement) DismissEditor(false); return; }
        if (currentTag.EditorPill is not { IsArrangeValid: true } pill || !pill.IsDescendantOf(this)) return;
        var pillBounds = Rect.Intersect(new Rect(pill.RenderSize), currentTag.VisibleLabelClip.Bounds);
        if (pillBounds.IsEmpty)
        {
            if (!editorAwaitingPlacement) DismissEditor(false);
            return;
        }
        var bounds = pill.TransformToAncestor(this).TransformBounds(pillBounds);
        var visibleLeft = Math.Max(0, bounds.Left);
        var visibleRight = Math.Min(ViewportWidth, bounds.Right);
        if (visibleRight <= visibleLeft)
        {
            if (!editorAwaitingPlacement) DismissEditor(false);
            return;
        }
        if (PresentEditor is null)
        {
            EditorPopup.PlacementTarget = this;
            EditorPopup.PlacementRectangle = new Rect(visibleLeft, bounds.Y, visibleRight - visibleLeft, bounds.Height);
        }
        if (editorAwaitingPlacement)
        {
            editorAwaitingPlacement = false;
            if (PresentEditor is not null) PresentEditor(true, pill);
            else EditorPopup.IsOpen = true;
        }
    }
    private void OnEditorClosed(object sender, EventArgs e) => DismissEditor(false);
    private void OnEditorPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && ValueEditor.HandleEscape()) { e.Handled = true; DismissEditor(); }
    }
    private void OnEditorPillClick(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button { IsEnabled: true } pill ||
            FindZone(pill) is not { Point: { } point } zone || zone.EditorPill != pill ||
            FindRealizedTag(point.Id) != zone) return;

        OpenEditor(point.Id);
        e.Handled = true;
    }
}
