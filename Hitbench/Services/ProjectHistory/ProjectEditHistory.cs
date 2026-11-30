using Hitbench.Core.Entities;

namespace Hitbench.Services.ProjectHistory;

internal sealed class ProjectEditHistory(long maximumBytes = 64L * 1024 * 1024)
{
    private readonly LinkedList<ProjectHistoryEntry> undo = new();
    private readonly Stack<ProjectHistoryEntry> redo = new();

    internal const long PendingNoteSpillThreshold = 1024L * 1024;
    internal long RetainedBytes { get; private set; }

    internal bool CanRetain(long bytes) => bytes <= maximumBytes;

    internal ProjectHistoryEntry? Peek(bool redoEdit) =>
        redoEdit ? redo.TryPeek(out var entry) ? entry : null : undo.Last?.Value;

    internal void Record(ProjectHistoryEntry entry)
    {
        while (redo.TryPop(out var oldRedo)) Release(oldRedo);
        undo.AddLast(entry);
        RetainedBytes += entry.EstimatedBytes;
        while (RetainedBytes > maximumBytes && undo.First is { } oldest)
        {
            undo.RemoveFirst();
            Release(oldest.Value);
        }
    }

    internal void Advance(ProjectHistoryEntry entry, bool redoEdit)
    {
        if (!ReferenceEquals(Peek(redoEdit), entry))
            throw new InvalidOperationException("The project history position changed during replay.");
        if (redoEdit) { redo.Pop(); undo.AddLast(entry); }
        else { undo.RemoveLast(); redo.Push(entry); }
    }

    internal void Clear()
    {
        foreach (var entry in undo) Release(entry);
        undo.Clear();
        while (redo.TryPop(out var entry)) Release(entry);
    }

    private void Release(ProjectHistoryEntry entry)
    {
        RetainedBytes -= entry.EstimatedBytes;
        foreach (var change in entry.Changes) change.Release?.Invoke();
    }

    internal void PruneTrack(Track track)
    {
        bool RefersToTrack(ProjectHistoryEntry entry) =>
            entry.Changes.Any(change => ReferenceEquals(change.Track, track)) ||
            entry.Nodes?.Any(node => ReferenceEquals(node.Track, track) || ReferenceEquals(node.DestinationTrack, track)) == true;

        for (var node = undo.First; node is not null;)
        {
            var next = node.Next;
            if (RefersToTrack(node.Value))
            {
                undo.Remove(node);
                Release(node.Value);
            }
            node = next;
        }

        var retained = new List<ProjectHistoryEntry>();
        while (redo.TryPop(out var entry))
        {
            if (RefersToTrack(entry)) Release(entry);
            else retained.Add(entry);
        }
        for (var i = retained.Count - 1; i >= 0; i--) redo.Push(retained[i]);
    }

    internal void RewriteSampleNames(Func<string, string> rewrite)
    {
        var rewritten = new HashSet<Sample>();
        for (var node = undo.First; node is not null; node = node.Next) node.Value = Rewrite(node.Value);
        var entries = redo.Reverse().Select(Rewrite).ToArray();
        redo.Clear();
        foreach (var entry in entries) redo.Push(entry);

        ProjectHistoryEntry Rewrite(ProjectHistoryEntry entry)
        {
            if (entry.Nodes is null) return entry;
            var nodes = entry.Nodes.Select(node =>
            {
                if (rewritten.Add(node.Sample)) node.Sample.FileName = rewrite(node.Sample.FileName);
                return node with
                {
                    PreviousFileName = node.PreviousFileName is { } before ? rewrite(before) : null,
                    NextFileName = node.NextFileName is { } after ? rewrite(after) : null
                };
            }).ToArray();
            return entry with { Nodes = nodes };
        }
    }
}
