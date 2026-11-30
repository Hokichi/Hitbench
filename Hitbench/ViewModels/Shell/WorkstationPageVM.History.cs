using CommunityToolkit.Mvvm.Input;
using Hitbench.Core.Entities;
using Hitbench.Resources.DataModels;
using Hitbench.Services;
using Hitbench.Services.ProjectHistory;

namespace Hitbench.ViewModels.Shell;

public partial class WorkstationPageVM
{
    private readonly ProjectEditHistory history = new();
    private bool replayingHistory;

    private bool CanReplayHistory => CanEditTracks && !replayingHistory && !IsNodeDragActive && !IsNodeEditBusy &&
        !folderRenamesActive && !IsInstrumentalTransportBlocked && !importBusy && !removalBusy && !trackAppearancePending && !IsTrackRenamePending && volumeEditTrack is null;

    public bool CanUndo => CanReplayHistory && history.Peek(false) is not null;
    public bool CanRedo => CanReplayHistory && history.Peek(true) is not null;

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private async Task UndoAsync() => await ReplayProjectEditAsync(false);

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private async Task RedoAsync() => await ReplayProjectEditAsync(true);

    private async Task<ProjectHistoryEntry?> ReplayProjectEditAsync(bool redo)
    {
        if (!CanReplayHistory || history.Peek(redo) is not { } entry) return null;

        replayingHistory = true;
        NotifyHistoryState();
        try
        {
            if (activeInstrumentContext is { } context && ActiveInstrument(context) is { } instrument &&
                entry.Changes.Any(change => ReferenceEquals(redo ? change.RemovesTrackOnRedo :
                    change.RemovesTrackOnUndo, instrument) ||
                    (redo ? change.RemovedTracksOnRedo : change.RemovedTracksOnUndo)?.Contains(instrument) == true))
                await SettleInstrumentalEditorAsync();

            if (await entry.PrepareAsync(!redo, tracks) is not { } apply) return null;
            apply();
            history.Advance(entry, redo);
        }
        catch (Exception error)
        {
            ErrorMessage = error.Message;
            return null;
        }
        finally
        {
            replayingHistory = false;
            NotifyHistoryState();
        }

        PublishProjectHistoryEdit(entry);
        return entry;
    }

    private void PublishProjectHistoryEdit(ProjectHistoryEntry entry)
    {
        instrumentRevision++;
        if (entry.Changes.Count > 0)
        {
            NotifyTrackPresentation();
            RefreshDefaultTrackState();
            OnPropertyChanged(nameof(AllowDefaults));
            OnPropertyChanged(nameof(SkinDefaultFiles));
            PublishSkinDefaultsState();
        }
        if (entry.Changes.Any(change => change.AffectsControlPoints))
            FinishControlPointMutation(true, queueSave: false);
        PublishNodeChange();
    }

    private static ProjectHistoryChange ValueChange<T>(Func<T> read, Action<T> apply, T before, T after,
        bool controlPoint = false) => new(undo =>
    {
        if (!EqualityComparer<T>.Default.Equals(read(), undo ? after : before)) return null;
        return () => apply(undo ? before : after);
    }, AffectsControlPoints: controlPoint);

    private void RecordControlPointChange(ProjectHistoryChange change)
    {
        history.Record(new([change]));
        NotifyHistoryState();
    }

    private bool CanRetainNodeHistory(int count) =>
        history.CanRetain(ProjectHistoryEntry.EstimateNodeBytes(count)) ||
        RejectPaste("There is too much sample history to record the edit.");

    private void RecordNodeHistory(IReadOnlyList<NodeHistoryEntry> entries)
    {
        var changed = entries.Where(entry => entry.Operation != NodeHistoryOperation.Movement ||
            entry.PreviousTimestamp != entry.NextTimestamp || entry.DestinationTrack is not null).ToArray();
        if (changed.Length > 0) history.Record(new([], changed));
    }

    private async Task<ProjectHistoryChange> PrepareNoteHistoryAsync(InstrumentalTrack track,
        IReadOnlyList<InstrumentalNoteSnapshot> before, IReadOnlyList<InstrumentalNoteSnapshot> after,
        IReadOnlyList<Guid> affected, bool allowDiskSpill = true)
    {
        var prefix = 0;
        while (prefix < before.Count && prefix < after.Count && before[prefix] == after[prefix]) prefix++;
        var beforeEnd = before.Count;
        var afterEnd = after.Count;
        while (beforeEnd > prefix && afterEnd > prefix && before[beforeEnd - 1] == after[afterEnd - 1])
        {
            beforeEnd--;
            afterEnd--;
        }
        var payload = new ProjectNoteHistoryPayload(prefix, before.Skip(prefix).Take(beforeEnd - prefix).ToArray(),
            after.Skip(prefix).Take(afterEnd - prefix).ToArray());
        var bytes = InstrumentalNoteHistoryEntry.EstimateRetainedBytes(payload.Before.Length, payload.After.Length, affected.Count);
        if (!allowDiskSpill || bytes <= ProjectEditHistory.PendingNoteSpillThreshold || projectPath is null || projectFiles is null)
            return new(undo => PrepareNoteReplay(track, payload, undo), track, affected.ToArray(), EstimatedBytes: bytes);

        var store = new ProjectHistoryPayloadStore(projectPath);
        try
        {
            await store.WriteNotesAsync(payload, loadCancellation?.Token ?? CancellationToken.None);
            return new(_ => null, track, affected.ToArray(), EstimatedBytes: 192 + affected.Count * 16L,
                PrepareFromStorageAsync: async undo => PrepareNoteReplay(track, await store.LoadNotesAsync(), undo),
                Release: store.Release);
        }
        catch
        {
            store.Release();
            throw;
        }
    }

    private Action? PrepareNoteReplay(InstrumentalTrack track, ProjectNoteHistoryPayload payload, bool undo)
    {
        if (!tracks.Contains(track)) return null;
        var current = NoteSnapshots(track);
        var expected = undo ? payload.After : payload.Before;
        var restored = undo ? payload.Before : payload.After;
        if (payload.Index > current.Length - expected.Length ||
            !current.Skip(payload.Index).Take(expected.Length).SequenceEqual(expected)) return null;
        InstrumentalNoteSnapshot[] desired = [.. current.Take(payload.Index), .. restored,
            .. current.Skip(payload.Index + expected.Length)];
        if (!CanApplyInstrumentNotes(track, desired)) return null;
        return () =>
        {
            if (!TryApplyInstrumentNotes(track, desired))
                throw new InvalidOperationException("The recorded notes could not be restored.");
        };
    }

    private void PublishNodeChange(bool queueUpdates = true)
    {
        CancelNodeDrag();
        PruneNodeSelection();
        samplesRevision++;
        OnPropertyChanged(nameof(SamplesRevision));
        NotifyHistoryState();
        if (queueUpdates)
        {
            QueuePlaybackUpdate();
            QueueSave();
        }
    }

    private async Task SettleHistoryReplayAsync()
    {
        if (UndoCommand.ExecutionTask is { } undo) await undo;
        if (RedoCommand.ExecutionTask is { } redo) await redo;
        await instrumentHistoryReplay;
        await pendingNoteHistoryCommit;
        if (ResnapAllSamplesCommand.ExecutionTask is { } resnap) await resnap;
        if (volumeEditTrack is { } edited) EndTrackVolumeEdit(edited, commit: false);
    }

    private void NotifyHistoryState()
    {
        NotifyTrackAuditionState();
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
        ResnapAllSamplesCommand.NotifyCanExecuteChanged();
        PublishInstrumentSnapshot();
    }
}
