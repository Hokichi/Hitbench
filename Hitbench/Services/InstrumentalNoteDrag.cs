using Hitbench.Core.Constants;
using Hitbench.Core.Entities;
using Hitbench.Resources.DataModels;

namespace Hitbench.Services;

internal sealed class InstrumentalNoteDrag
{
    private readonly double durationMilliseconds;
    private readonly HashSet<(string Key, int Timestamp)> occupied;
    private readonly HashSet<(string Key, int Timestamp)> stationary;
    private readonly int firstTimestamp;
    private readonly int lastTimestamp;
    private readonly int anchorPitch;

    private InstrumentalNoteDrag(IReadOnlyList<InstrumentalNoteSnapshot> sources, InstrumentalNoteSnapshot anchor,
        IReadOnlyList<InstrumentalNoteSnapshot> notes, HashSet<Guid> sourceIds, double durationMilliseconds)
    {
        Sources = sources;
        Anchor = anchor;
        this.durationMilliseconds = durationMilliseconds;
        InstrumentalKeys.TryGetIndex(anchor.Key, out anchorPitch);
        occupied = notes.Select(note => (note.Key, note.Timestamp)).ToHashSet();
        stationary = notes.Where(note => !sourceIds.Contains(note.Id)).Select(note => (note.Key, note.Timestamp)).ToHashSet();
        firstTimestamp = sources.Min(note => note.Timestamp);
        lastTimestamp = sources.Max(note => note.Timestamp);
    }

    internal IReadOnlyList<InstrumentalNoteSnapshot> Sources { get; }
    internal InstrumentalNoteSnapshot Anchor { get; }

    internal static InstrumentalNoteDrag? Create(IReadOnlyList<InstrumentalNoteSnapshot> notes,
        IReadOnlyList<Guid> ids, Guid anchorId, double durationMilliseconds)
    {
        var selected = ids.ToHashSet();
        var sources = notes.Where(note => selected.Contains(note.Id) && !note.IsReadOnly &&
            note.Timestamp >= 0 && note.Timestamp < durationMilliseconds).ToArray();
        var anchor = sources.FirstOrDefault(note => note.Id == anchorId);
        if (anchor is null || sources.Any(note => !InstrumentalKeys.TryGetIndex(note.Key, out _))) return null;
        return new(Array.AsReadOnly(sources), anchor, notes, sources.Select(note => note.Id).ToHashSet(), durationMilliseconds);
    }

    internal (InstrumentalNoteSnapshot[] Notes, bool HasCollision, bool IsUnchanged)? GetDestination(
        string key, double requestedMilliseconds, IReadOnlyList<UninheritedPoint> timing, int subdivision, bool copy)
    {
        if (!InstrumentalKeys.TryGetIndex(key, out var targetPitch)) return null;
        var minimum = Anchor.Timestamp - firstTimestamp;
        var lastSongTimestamp = (int)Math.Min(int.MaxValue, Math.Ceiling(durationMilliseconds) - 1);
        var maximum = lastSongTimestamp - (lastTimestamp - Anchor.Timestamp);
        var snapped = BeatGridCalculator.GetNearestTimestamp(timing, subdivision, requestedMilliseconds,
            durationMilliseconds, minimum, maximum);
        if (snapped is null) return null;

        var timeDelta = snapped.Value - Anchor.Timestamp;
        var pitchDelta = targetPitch - anchorPitch;
        var destination = new InstrumentalNoteSnapshot[Sources.Count];
        var used = new HashSet<(string Key, int Timestamp)>();
        var unavailable = copy ? occupied : stationary;
        var collision = false;
        for (var i = 0; i < Sources.Count; i++)
        {
            var source = Sources[i];
            InstrumentalKeys.TryGetIndex(source.Key, out var pitch);
            pitch += pitchDelta;
            if (pitch < 0 || pitch >= InstrumentalKeys.All.Count) return null;
            var cell = (Key: InstrumentalKeys.GetName(pitch), Timestamp: source.Timestamp + timeDelta);
            if (!used.Add(cell) || unavailable.Contains(cell)) collision = true;
            destination[i] = source with { Key = cell.Key, Timestamp = cell.Timestamp };
        }
        return (destination, collision, timeDelta == 0 && pitchDelta == 0);
    }
}
