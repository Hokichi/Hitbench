using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Hitbench.Resources.Helpers;
using Hitbench.ViewModels.Shell;

namespace Hitbench.Views.Pages;

public partial class OHsWorkstationTimeline
{
    private (double X, TimeSpan Time, bool ClickOnly)? selectionAnchor;
    private bool sweeping;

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
        if (selectionAnchor is { } anchor && (!CanHandleWaveformPress || anchor.ClickOnly != viewModel.IsAdditionMode ||
            e.PropertyName == nameof(WorkstationPageVM.Waveform)))
            CancelWaveformSelection();
        if (e.PropertyName == nameof(WorkstationPageVM.WaveformSelection))
        {
            if (sweeping && viewModel.WaveformSelection is null) ReleaseSelectionPointer();
            RefreshSelectionBand();
        }
    }

    private bool CanHandleWaveformPress => !deactivationStarted && viewModel.CanPlaceSamples &&
        (viewModel.IsSelectionMode || viewModel.SelectedSamples.Count > 0);

    private TimeSpan? RangePosition(double x) => viewModel.Waveform is { } waveform
        ? OHsTimelineViewport.GetPositionAt(Math.Clamp(x, 0, TimelineViewportWidth), TimelineHorizontalOffset,
            TimelineContentWidth, waveform.Duration) : null;

    internal bool BeginWaveformSelection(double viewportX)
    {
        if (!CanHandleWaveformPress || IsScrubbing || selectionAnchor.HasValue || TimelineViewportWidth <= 0 ||
            RangePosition(viewportX) is not { } time || !(CaptureScrubPointer?.Invoke() ?? CaptureMouse())) return false;
        selectionAnchor = (viewportX, time, viewModel.IsAdditionMode);
        return true;
    }

    internal void UpdateWaveformSelection(double viewportX)
    {
        if (selectionAnchor is not { } anchor) return;
        if (!CanHandleWaveformPress || RangePosition(viewportX) is not { } time)
        {
            CancelWaveformSelection();
            return;
        }
        if (!sweeping)
        {
            if (Math.Abs(viewportX - anchor.X) < SystemParameters.MinimumHorizontalDragDistance) return;
            if (anchor.ClickOnly || !viewModel.BeginWaveformSweep(anchor.Time))
            {
                ReleaseSelectionPointer();
                return;
            }
            sweeping = true;
        }
        viewModel.UpdateWaveformSweep(time);
    }

    internal void CompleteWaveformSelection(double viewportX)
    {
        UpdateWaveformSelection(viewportX);
        if (!selectionAnchor.HasValue) return;
        var commit = sweeping;
        ReleaseSelectionPointer();
        if (commit) viewModel.FinishWaveformSweep();
        else viewModel.TryDeselectNodes();
    }

    internal bool CancelWaveformSelection()
    {
        if (!selectionAnchor.HasValue) return false;
        var restore = sweeping;
        ReleaseSelectionPointer();
        if (restore) viewModel.CancelWaveformSweep();
        return true;
    }

    private void ReleaseSelectionPointer()
    {
        selectionAnchor = null;
        sweeping = false;
        if (ReleaseScrubPointer is { } release) release();
        else if (IsMouseCaptured) ReleaseMouseCapture();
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
        if (viewModel?.WaveformSelection is not { } range ||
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
