using Hitbench.Core.Entities;
using Hitbench.Services;

namespace Hitbench.ViewModels.Shell;

public partial class WorkstationPageVM
{
    private readonly Dictionary<Track, SampleTimeIndex> sweepIndices = new(ReferenceEqualityComparer.Instance);
    private IReadOnlyCollection<Sample>? beforeSweep;
    private int sweepGeneration;
    private TimeSpan sweepAnchor;

    public (TimeSpan Start, TimeSpan End)? WaveformSelection
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public bool BeginWaveformSweep(TimeSpan anchor)
    {
        if (beforeSweep is not null || !IsSelectionMode || !CanPlaceSamples || Waveform is not { } waveform) return false;
        CancelNodeDrag();
        beforeSweep = selectedNodes;
        sweepGeneration = loadGeneration;
        sweepAnchor = TimeSpan.FromTicks(Math.Clamp(anchor.Ticks, 0, waveform.Duration.Ticks));
        WaveformSelection = (sweepAnchor, sweepAnchor);
        return true;
    }

    public void UpdateWaveformSweep(TimeSpan end)
    {
        if (beforeSweep is null) return;
        if (!IsSelectionMode || !CanPlaceSamples || sweepGeneration != loadGeneration || Waveform is not { } waveform)
        {
            CancelWaveformSweep();
            return;
        }
        end = TimeSpan.FromTicks(Math.Clamp(end.Ticks, 0, waveform.Duration.Ticks));
        var (left, right) = end < sweepAnchor ? (end, sweepAnchor) : (sweepAnchor, end);
        WaveformSelection = (left, right);
        var matches = new List<Sample>();
        foreach (var track in tracks)
        {
            if (!CanEditTrackGrid(track)) continue;
            if (!sweepIndices.TryGetValue(track, out var index)) sweepIndices[track] = index = new SampleTimeIndex();
            index.Update(track.Samples, SamplesRevision);
            matches.AddRange(index.Query(left.TotalMilliseconds, right.TotalMilliseconds));
        }
        PublishNodeSelection(matches.Distinct().ToArray());
    }

    public void FinishWaveformSweep()
    {
        beforeSweep = null;
        sweepIndices.Clear();
        WaveformSelection = null;
    }

    public void CancelWaveformSweep()
    {
        if (beforeSweep is not { } previous) return;
        FinishWaveformSweep();
        RestoreNodeSelection(previous, sweepGeneration);
    }
}
