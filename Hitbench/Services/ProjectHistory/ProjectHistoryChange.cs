using Hitbench.Core.Entities;

namespace Hitbench.Services.ProjectHistory;

internal sealed record ProjectHistoryChange(
    Func<bool, Action?> Prepare,
    Track? Track = null,
    IReadOnlyList<Guid>? AffectedNoteIds = null,
    bool AffectsControlPoints = false,
    bool AffectsTrackCollection = false,
    Track? RemovesTrackOnUndo = null,
    Track? RemovesTrackOnRedo = null,
    IReadOnlyList<Track>? RemovedTracksOnUndo = null,
    IReadOnlyList<Track>? RemovedTracksOnRedo = null,
    long EstimatedBytes = 192,
    Func<bool, Task<Action?>>? PrepareFromStorageAsync = null,
    Action? Release = null);
