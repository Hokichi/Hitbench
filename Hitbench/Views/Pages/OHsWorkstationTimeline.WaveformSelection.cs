using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Hitbench.Resources.Helpers;
using Hitbench.ViewModels.Shell;

namespace Hitbench.Views.Pages;

public partial class OHsWorkstationTimeline
{
    private (double X, TimeSpan Time)? selectionAnchor;
    private (TimeSpan Start, TimeSpan End)? previewRange;

    private void ChangeSelectionOwner(WorkstationPageVM? owner)
    {
        Reset();
        if (viewModel is not null)
            PropertyChangedEventManager.RemoveHandler(viewModel, OnSelectionChanged, string.Empty);
        viewModel = owner!;
        if (owner is not null)
            PropertyChangedEventManager.AddHandler(owner, OnSelectionChanged, string.Empty);
        RefreshSelectionBand();
    }

    private void OnSelectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(WorkstationPageVM.IsSelectionMode) or nameof(WorkstationPageVM.CanPlaceSamples)
            or nameof(WorkstationPageVM.Waveform) or nameof(WorkstationPageVM.SelectedSamples))
        {
            if (!CanSelectRange || e.PropertyName is nameof(WorkstationPageVM.Waveform) or nameof(WorkstationPageVM.SelectedSamples))
                CancelWaveformSelection();
        }
        if (e.PropertyName is nameof(WorkstationPageVM.WaveformSelection) or nameof(WorkstationPageVM.Waveform))
            RefreshSelectionBand();
    }

    private bool CanSelectRange => !deactivationStarted && viewModel.IsSelectionMode && viewModel.CanPlaceSamples;

    private TimeSpan? RangePosition(double x) => viewModel.Waveform is { } waveform
        ? OHsTimelineViewport.GetPositionAt(Math.Clamp(x, 0, TimelineViewportWidth), TimelineHorizontalOffset,
            TimelineContentWidth, waveform.Duration) : null;

    internal bool BeginWaveformSelection(double viewportX)
    {
        if (!CanSelectRange || IsScrubbing || selectionAnchor.HasValue || TimelineViewportWidth <= 0 ||
            RangePosition(viewportX) is not { } time || !(CaptureScrubPointer?.Invoke() ?? CaptureMouse())) return false;
        selectionAnchor = (viewportX, time);
        return true;
    }

    internal void UpdateWaveformSelection(double viewportX)
    {
        if (selectionAnchor is not { } anchor) return;
        if (!CanSelectRange || RangePosition(viewportX) is not { } time)
        {
            CancelWaveformSelection();
            return;
        }
        if (!previewRange.HasValue && Math.Abs(viewportX - anchor.X) < SystemParameters.MinimumHorizontalDragDistance) return;
        previewRange = time < anchor.Time ? (time, anchor.Time) : (anchor.Time, time);
        RefreshSelectionBand();
    }

    internal void CompleteWaveformSelection(double viewportX)
    {
        UpdateWaveformSelection(viewportX);
        var range = previewRange;
        if (CancelWaveformSelection() && range is { } selected && selected.Start < selected.End)
            viewModel.SelectWaveformRange(selected.Start, selected.End);
    }

    internal bool CancelWaveformSelection()
    {
        if (!selectionAnchor.HasValue) return false;
        selectionAnchor = null;
        previewRange = null;
        if (ReleaseScrubPointer is { } release) release();
        else if (IsMouseCaptured) ReleaseMouseCapture();
        RefreshSelectionBand();
        return true;
    }

    private void OnWaveformRightDown(object sender, MouseButtonEventArgs e)
    {
        if (BeginWaveformSelection(ScrubPointer(e))) e.Handled = true;
    }

    protected override void OnPreviewMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseRightButtonUp(e);
        if (!selectionAnchor.HasValue) return;
        CompleteWaveformSelection(ScrubPointer(e));
        e.Handled = true;
    }

    internal static (double Left, double Width) ProjectRange((TimeSpan Start, TimeSpan End) range,
        TimeSpan duration, double width, double offset) =>
        (range.Start / duration * width - offset, (range.End - range.Start) / duration * width);

    private void RefreshSelectionBand()
    {
        if ((previewRange ?? viewModel?.WaveformSelection) is not { } range ||
            viewModel?.Waveform is not { } waveform || waveform.Duration <= TimeSpan.Zero || TimelineContentWidth <= 0)
        {
            SelectionBand.Visibility = Visibility.Collapsed;
            return;
        }
        var (left, width) = ProjectRange(range, waveform.Duration, TimelineContentWidth, TimelineHorizontalOffset);
        Canvas.SetLeft(SelectionBand, left);
        SelectionBand.Width = width;
        SelectionBand.Visibility = width > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
