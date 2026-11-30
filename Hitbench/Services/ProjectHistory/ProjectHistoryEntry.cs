using Hitbench.Core.Entities;
using Hitbench.Services.FileSystem;

namespace Hitbench.Services.ProjectHistory;

internal sealed record ProjectHistoryEntry(
    IReadOnlyList<ProjectHistoryChange> Changes,
    IReadOnlyList<NodeHistoryEntry>? Nodes = null,
    ProjectFileChangeSet? Files = null)
{
    internal static long EstimateNodeBytes(int count) => 128 + count * 160L;

    internal long EstimatedBytes => EstimateNodeBytes(Nodes?.Count ?? 0) + Changes.Sum(change => change.EstimatedBytes);

    internal Action? TryPrepare(bool undo, IReadOnlyCollection<Track> tracks)
    {
        if (Changes.Any(change => change.PrepareFromStorageAsync is not null))
            throw new InvalidOperationException("Disk-backed history must be prepared asynchronously.");
        return PrepareAsync(undo, tracks).GetAwaiter().GetResult();
    }

    internal async Task<Action?> PrepareAsync(bool undo, IReadOnlyCollection<Track> tracks)
    {
        var actions = new List<Action>(Changes.Count + 1);
        if (Nodes is { Count: > 0 })
        {
            if (NodeHistoryManager.PrepareReplay(Nodes, tracks, undo) is not { } applyNodes) return null;
            actions.Add(applyNodes);
        }
        var changes = undo ? Changes.Reverse() : Changes;
        foreach (var change in changes)
        {
            var apply = change.PrepareFromStorageAsync is { } load ? await load(undo) : change.Prepare(undo);
            if (apply is null) return null;
            actions.Add(apply);
        }

        return () =>
        {
            foreach (var action in actions) action();
        };
    }
}
