using Hitbench.Core.Entities;

namespace Hitbench.Resources.DataModels;

public sealed class OHsInstrumentalTimelineSnapshot(InstrumentalTrackContext context, long revision,
    TimeSpan duration, TimeSpan position, bool isPlaying, bool canEdit, bool canUseTransport,
    OHsTimingSnapshot timing, double zoomFactor,
    int selectedSubdivisionIndex, bool scrollWithMarker, string? playbackWarning, bool isAdditionMode = true, bool shouldInstTracksAutoPlay = false)
{
    private static readonly int[] subdivisions = [1, 2, 3, 4, 5, 6, 8, 12, 16];

    public OHsInstrumentalTimelineSnapshot(InstrumentalTrackContext context, long revision,
        TimeSpan duration, TimeSpan position, bool isPlaying, bool canEdit, bool canUseTransport,
        IReadOnlyList<UninheritedPoint> uninheritedPoints, double zoomFactor,
        int selectedSubdivisionIndex, bool scrollWithMarker, string? playbackWarning, bool isAdditionMode = true, bool shouldInstTracksAutoPlay = false)
        : this(context, revision, duration, position, isPlaying, canEdit, canUseTransport,
            new OHsTimingSnapshot(uninheritedPoints), zoomFactor, selectedSubdivisionIndex, scrollWithMarker, playbackWarning, isAdditionMode, shouldInstTracksAutoPlay)
    { }

    public InstrumentalTrackContext Context { get; } = context;
    public long Revision { get; } = revision;
    public TimeSpan Duration { get; } = duration;
    public TimeSpan Position { get; } = position;
    public bool ShouldInstTracksAutoPlay { get; } = shouldInstTracksAutoPlay;
    public bool IsAdditionMode { get; } = isAdditionMode;
    public bool IsPlaying { get; } = isPlaying;
    public bool CanEdit { get; } = canEdit;
    public bool CanUseTransport { get; } = canUseTransport;
    public IReadOnlyList<UninheritedPoint> UninheritedPoints => timing.UninheritedPoints;
    public double ZoomFactor { get; } = zoomFactor;

    public int SelectedSubdivisionIndex { get; } = selectedSubdivisionIndex is >= 0 and <= 8
        ? selectedSubdivisionIndex : throw new ArgumentOutOfRangeException(nameof(selectedSubdivisionIndex));

    public int Subdivision => subdivisions[SelectedSubdivisionIndex];
    public bool ScrollWithMarker { get; } = scrollWithMarker;
    public string? PlaybackWarning { get; } = playbackWarning;
}