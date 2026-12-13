namespace Hitbench.ViewModels.Shell;

public partial class WorkstationPageVM
{
    public (TimeSpan Start, TimeSpan End)? WaveformSelection
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public void SelectWaveformRange(TimeSpan start, TimeSpan end)
    {
        if (!IsSelectionMode || !CanPlaceSamples || Waveform is not { } waveform) return;
        if (start > end) (start, end) = (end, start);
        start = TimeSpan.FromTicks(Math.Clamp(start.Ticks, 0, waveform.Duration.Ticks));
        end = TimeSpan.FromTicks(Math.Clamp(end.Ticks, 0, waveform.Duration.Ticks));
        SetNodeSelection(tracks.Where(CanEditTrackGrid).SelectMany(track => track.Samples)
            .Where(sample => sample.Timestamp >= start.TotalMilliseconds && sample.Timestamp <= end.TotalMilliseconds));
        WaveformSelection = selectedNodes.Count == 0 ? null : (start, end);
    }
}
