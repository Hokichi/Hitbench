using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Hitbench.Core.Constants;
using Hitbench.Core.Entities;
using Hitbench.Resources.DataModels;
using Hitbench.Resources.Messages;
using Hitbench.Services;
using Hitbench.Services.FileSystem;
using Hitbench.Services.ProjectHistory;
using System.IO;

namespace Hitbench.ViewModels.Shell;

public partial class WorkstationPageVM
{
    private readonly Dictionary<InstrumentalTrack, Guid> instrumentIds = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<InstrumentalNote, Guid> instrumentNoteIds = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Guid, WeakReference<InstrumentalNote>> detachedInstrumentNotes = new();
    private readonly Dictionary<Guid, long> instrumentEventIds = [];
    private long InstrumentEventId(Guid id)
    { if (!instrumentEventIds.TryGetValue(id, out var value)) instrumentEventIds[id] = value = nextSampleEventId++; return value; }
    private InstrumentalTrackContext? activeInstrumentContext;
    private CancellationTokenSource? instrumentCancellation;
    private Task? instrumentWorkflow;
    private bool instrumentBusy;
    private long instrumentRevision, saveStateVersion;
    private int pendingProjectWrites;
    public bool CanAddInstrumentalTrack => CanAddTrack && !instrumentBusy;
    public bool CanOpenInstrumentalEditor => CanRequestDrawer && Waveform is not null && instrumentDialogs is not null && messenger is not null;
    private Guid InstrumentId(InstrumentalTrack track)
    { if (!instrumentIds.TryGetValue(track, out var id)) instrumentIds[track] = id = Guid.NewGuid(); return id; }
    private Guid InstrumentNoteId(InstrumentalNote note)
    { if (!instrumentNoteIds.TryGetValue(note, out var id)) instrumentNoteIds[note] = id = Guid.NewGuid(); return id; }
    private InstrumentalTrack? ActiveInstrument(InstrumentalTrackContext context) =>
        activeInstrumentContext == context && Project is not null && context.ProjectSessionId == sampleSession
        ? tracks.OfType<InstrumentalTrack>().FirstOrDefault(t => InstrumentId(t) == context.TrackId) : null;
    private InstrumentalNoteSnapshot[] NoteSnapshots(InstrumentalTrack track) =>
        track.Notes.Select(n => new InstrumentalNoteSnapshot(InstrumentNoteId(n), n.Key, n.Timestamp, n.IsReadOnly)).ToArray();
    private InstrumentalTrackSnapshot InstrumentSnapshot(InstrumentalTrack track, InstrumentalTrackContext context) =>
        new(context, track.Name, track.Volume, track.KeyFiles, NoteSnapshots(track), sampleFiles is null ? null : availableSamples.ToArray(), instrumentRevision, track.FolderName,
            tracks.OfType<InstrumentalTrack>().Where(t => t != track && t.FolderName.Length > 0).Select(t => t.FolderName).ToArray(), CanUndo, CanRedo, tracks.IndexOf(track), track.Color);
    private void PublishInstrumentSnapshot()
    {
        if (activeInstrumentContext is { } context && ActiveInstrument(context) is { } track)
            messenger?.Send(new InstrumentalTrackChangedMessage(InstrumentSnapshot(track, context)));
    }
    private void PublishInstrumentSaveState()
    {
        saveStateVersion++;
        if (activeInstrumentContext is { } context)
            messenger?.Send(new InstrumentalSaveStateChangedMessage(context, saveStateVersion, pendingProjectWrites > 0, SaveError));
    }
    private void RegisterInstrumentMessages()
    {
        if (messenger is null) return;
        messenger.Register<OHsInstrumentalKeysMappingRequestedMessage>(this, (_, m) =>
        {
            if (requestedDrawerKind == OHsWorkstationDrawerKind.Arrangement && CanOpenInstrumentalEditor && ActiveInstrument(m.Context) is not null)
            {
                mappingHandoff = PrepareKeysMappingHandoffAsync(m.Context, drawerRequestGeneration, sampleSession);
            }
        });
        messenger.Register<OHsInstrumentalTimelineEditRequestedMessage>(this, (_, m) => ReceiveInstrumentTimelineEdit(m));
        messenger.Register<ReplaceInstrumentalNotesRequestedMessage>(this, (_, m) =>
        {
            if (ActiveInstrument(m.Context) is not { } track) return;
            if (m.ExpectedRevision != instrumentRevision) { InstrumentResult(m.Context, m.RequestId, false, null, "Notes changed. Retry the edit."); return; }
            CommitInstrumentNotes(track, m.Context, m.RequestId, m.DesiredNotes, m.AffectedNoteIds);
        });
        messenger.Register<ReplayInstrumentalNoteHistoryRequestedMessage>(this, (_, message) =>
        {
            if (ActiveInstrument(message.Context) is { } track && !replayingHistory)
                instrumentHistoryReplay = ReplayInstrumentHistoryAsync(message, track);
        });
        messenger.Register<PlaceInstrumentalNoteRequestedMessage>(this, (_, m) => PlaceInstrumentNote(m));
        messenger.Register<MoveInstrumentalNoteRequestedMessage>(this, (_, m) => MoveInstrumentNote(m));
        messenger.Register<RemoveInstrumentalNoteRequestedMessage>(this, (_, m) => RemoveInstrumentNote(m));
        messenger.Register<InstrumentalEditorReadyMessage>(this, (_, m) =>
        { if (ActiveInstrument(m.Context) is not null) { PublishInstrumentSnapshot(); PublishInstrumentSaveState(); PublishInstrumentTimeline(); } });
    }
    private Task instrumentHistoryReplay = Task.CompletedTask;

    private async Task ReplayInstrumentHistoryAsync(ReplayInstrumentalNoteHistoryRequestedMessage message, InstrumentalTrack track)
    {
        var entry = await ReplayProjectEditAsync(message.Redo);
        if (ActiveInstrument(message.Context) != track) return;
        var noteIds = track.Notes.Select(InstrumentNoteId).ToHashSet();
        var edits = entry?.Changes.Where(change => ReferenceEquals(change.Track, track) &&
            change.AffectedNoteIds is not null).ToArray() ?? [];
        var selected = edits.SelectMany(change => change.AffectedNoteIds!)
            .Where(noteIds.Contains).Distinct().ToArray();
        messenger?.Send(new InstrumentalEditResultMessage(message.Context, message.RequestId, entry is not null,
            selected.Length > 0 ? selected[0] : null, entry is null ? "No project edit to replay." : null)
        { SelectedNoteIds = Array.AsReadOnly(selected), PreserveSelection = edits.Length == 0 });
    }

    private bool CanViewArrangement(InstrumentalTrack? track) =>
        CanOpenInstrumentalEditor && track is not null && tracks.Contains(track);
    [RelayCommand(CanExecute = nameof(CanViewArrangement), AllowConcurrentExecutions = true)]
    private Task ViewArrangementAsync(InstrumentalTrack track) =>
        CanViewArrangement(track) ? OpenInstrumentAsync(track, true) : Task.CompletedTask;
    private bool CanMapInstrument(Track? track) => track is InstrumentalTrack && tracks.Contains(track) && CanOpenInstrumentalEditor;
    [RelayCommand(CanExecute = nameof(CanMapInstrument), AllowConcurrentExecutions = true)]
    private Task KeysMappingAsync(Track? track) => CanMapInstrument(track) && track is InstrumentalTrack instrument
        ? OpenInstrumentAsync(instrument, false) : Task.CompletedTask;
    private OHsWorkstationDrawerKind? requestedDrawerKind;
    private InstrumentalTrack? requestedDrawerTrack;
    private long drawerRequestGeneration;
    private Task drawerTransitions = Task.CompletedTask;
    private Task mappingHandoff = Task.CompletedTask;
    private bool settlingInstrumentalEditor;
    private InstrumentalTrackContext? mappingTransportOwner;
    private InstrumentalTrackContext? mappingReturnContext;
    private bool settlingDrawers;
    public bool IsInstrumentalTransportBlocked => mappingTransportOwner is not null;
    private bool CanRequestDrawer => !settlingDrawers && CanEditTracks && !folderRenamesActive && !IsNodeEditBusy && !importBusy && !removalBusy;

    private Task OpenInstrumentAsync(InstrumentalTrack track, bool arrangement) =>
        RequestWorkstationDrawerAsync(arrangement ? OHsWorkstationDrawerKind.Arrangement : OHsWorkstationDrawerKind.KeysMapping, track);

    private Task RequestWorkstationDrawerAsync(OHsWorkstationDrawerKind kind, InstrumentalTrack? track = null)
    {
        if (!CanRequestDrawer || settlingInstrumentalEditor || projectPath is null || track is null || !tracks.Contains(track)) return Task.CompletedTask;
        // An explicit menu/drawer request replaces any pending arrangement round trip, including a same-drawer request.
        mappingReturnContext = null;
        if (requestedDrawerKind == kind && ReferenceEquals(requestedDrawerTrack, track)) return Task.CompletedTask;
        var request = ++drawerRequestGeneration;
        var session = sampleSession;
        requestedDrawerKind = kind; requestedDrawerTrack = track;
        if (kind != OHsWorkstationDrawerKind.KeysMapping) instrumentCancellation?.Cancel();
        Task ownedLifetime = Task.CompletedTask;
        var transition = TransitionDrawerAsync(drawerTransitions, request, session, kind, track, task => ownedLifetime = task);
        drawerTransitions = transition;
        return AwaitRequestAsync();
        async Task AwaitRequestAsync() { await transition; await ownedLifetime; }
    }
    private async Task TransitionDrawerAsync(Task previous, long request, Guid session, OHsWorkstationDrawerKind kind, InstrumentalTrack? track, Action<Task> ownLifetime)
    {
        try
        {
            await previous;
            if (request != drawerRequestGeneration || session != sampleSession || !CanRequestDrawer) return;
            if (kind == OHsWorkstationDrawerKind.KeysMapping)
            {
                samplesRequestedOpen = false;
                var sampleRequest = ++sampleManagerRequestGeneration;
                if (!await CloseSampleManagerAsync(loadCancellation?.Token ?? default))
                {
                    if (request == drawerRequestGeneration)
                    {
                        requestedDrawerKind = activeInstrumentContext is null ? null : OHsWorkstationDrawerKind.Arrangement;
                        requestedDrawerTrack = activeInstrumentContext is { } active ? ActiveInstrument(active) : null;
                        samplesRequestedOpen = managingSamples;
                    }
                    return;
                }
                if (sampleRequest != sampleManagerRequestGeneration)
                {
                    if (request == drawerRequestGeneration && activeInstrumentContext is { } active)
                    { requestedDrawerKind = OHsWorkstationDrawerKind.Arrangement; requestedDrawerTrack = ActiveInstrument(active); }
                    return;
                }
            }
            if (request != drawerRequestGeneration || session != sampleSession || !CanRequestDrawer) return;
            await SettlePresentedDrawerAsync();
            await DrainProjectSaveQueueAsync();
            if (request != drawerRequestGeneration || session != sampleSession || !CanRequestDrawer) return;
            await SettleInstrumentalFoldersAsync();
            if (request != drawerRequestGeneration || session != sampleSession || !CanRequestDrawer || projectPath is null) return;
            if (track is null || !tracks.Contains(track)) return;
            instrumentBusy = true;
            instrumentCancellation = CancellationTokenSource.CreateLinkedTokenSource(loadCancellation?.Token ?? default);
            activeInstrumentContext = new(projectPath, Project!.BeatmapPath, sampleSession, Guid.NewGuid(), InstrumentId(track));
            NotifyInstrumentState();
            instrumentWorkflow = RunInstrumentWorkflowAsync(track, kind == OHsWorkstationDrawerKind.Arrangement, activeInstrumentContext, request, instrumentCancellation.Token);
            ownLifetime(instrumentWorkflow);
            // Completed presenters are common in tests; preserve their observable completion without holding the queue for an open drawer.
            if (instrumentWorkflow.IsCompleted) await instrumentWorkflow;
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { ErrorMessage = error.Message; }
        finally
        {
            if (request == drawerRequestGeneration && !instrumentBusy)
            { requestedDrawerKind = null; requestedDrawerTrack = null; }
        }
    }
    private async Task RunInstrumentWorkflowAsync(InstrumentalTrack track, bool arrangement, InstrumentalTrackContext context, long request, CancellationToken token)
    {
        var arrangementHadContent = false;
        try
        {
            while (!token.IsCancellationRequested && ActiveInstrument(context) == track)
            {
                if (arrangement)
                {
                    requestedDrawerKind = OHsWorkstationDrawerKind.Arrangement;
                    arrangementHadContent = track.KeyFiles.Count > 0 || track.Notes.Count > 0;
                    await instrumentDialogs!.ShowArrangementAsync(new(InstrumentSnapshot(track, context), InstrumentTimeline(context)), token);
                    if (mappingReturnContext != context || !CanRequestDrawer) return;
                    await DrainProjectSaveQueueAsync();
                    arrangement = false;
                    continue;
                }
                requestedDrawerKind = OHsWorkstationDrawerKind.KeysMapping;
                mappingTransportOwner = context; NotifyInstrumentState(); PublishInstrumentTimeline();
                pendingPlayCancellation?.Cancel();
                // Coordinator serializes an already-entered Play ahead of Pause. Cancellation prevents a queued Play from entering later.
                await playback.PauseAsync(token); RefreshPlayback();
                token.ThrowIfCancellationRequested();
                if (ActiveInstrument(context) != track) return;
                await instrumentDialogs!.ShowKeysMappingAsync(InstrumentSnapshot(track, context), token);
                await DrainProjectSaveQueueAsync();
                if (mappingTransportOwner == context) mappingTransportOwner = null;
                NotifyInstrumentState(); PublishInstrumentTimeline();
                if (mappingReturnContext != context || token.IsCancellationRequested || !CanViewArrangement(track) ||
                    arrangementHadContent && track.KeyFiles.Count == 0 && track.Notes.Count == 0) return;
                mappingReturnContext = null;
                arrangement = true;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { ErrorMessage = error.Message; }
        finally
        {
            if (mappingReturnContext == context) mappingReturnContext = null;
            try { await DrainProjectSaveQueueAsync(); } catch (Exception error) { SaveError = error.Message; }
            if (mappingTransportOwner == context) mappingTransportOwner = null;
            if (activeInstrumentContext == context)
            {
                activeInstrumentContext = null; instrumentBusy = false;
                if (request == drawerRequestGeneration || ReferenceEquals(requestedDrawerTrack, track))
                { requestedDrawerKind = null; requestedDrawerTrack = null; }
                NotifyInstrumentState();
            }
        }
    }
    private async Task SettlePresentedDrawerAsync()
    {
        instrumentCancellation?.Cancel();
        if (instrumentWorkflow is { } editor) await editor;
        await instrumentTimelineNotifications;
        instrumentWorkflow = null;
        instrumentCancellation?.Dispose(); instrumentCancellation = null;
    }
    public async Task SettleInstrumentalEditorAsync()
    {
        settlingInstrumentalEditor = true;
        mappingReturnContext = null;
        ++drawerRequestGeneration; requestedDrawerKind = null; requestedDrawerTrack = null;
        instrumentCancellation?.Cancel();
        try { await drawerTransitions; await mappingHandoff; await SettlePresentedDrawerAsync(); }
        finally { settlingInstrumentalEditor = false; }
    }
    public async Task SettleWorkstationDrawersAsync()
    {
        settlingDrawers = true;
        managerCancellation?.Cancel(); instrumentCancellation?.Cancel();
        try { await Task.WhenAll(SettleInstrumentalEditorAsync(), SettleSampleManagerAsync()); }
        finally { settlingDrawers = false; }
    }
    private async Task PrepareKeysMappingHandoffAsync(InstrumentalTrackContext context, long request, Guid session)
    {
        try
        {
            samplesRequestedOpen = false;
            var sampleRequest = ++sampleManagerRequestGeneration;
            if (!await CloseSampleManagerAsync(instrumentCancellation?.Token ?? default))
            { if (sampleRequest == sampleManagerRequestGeneration) samplesRequestedOpen = managingSamples; return; }
            await DrainProjectSaveQueueAsync();
            if (settlingDrawers || settlingInstrumentalEditor || request != drawerRequestGeneration || session != sampleSession ||
                sampleRequest != sampleManagerRequestGeneration || !CanOpenInstrumentalEditor || ActiveInstrument(context) is null) return;
            mappingReturnContext = context;
            messenger?.Send(new OHsInstrumentalKeysMappingAcceptedMessage(context));
        }
        catch (OperationCanceledException) when (instrumentCancellation?.IsCancellationRequested == true || settlingDrawers) { }
        catch (Exception error) { ErrorMessage = error.Message; }
    }
    private async Task DrainProjectSaveQueueAsync()
    { await sampleChangeNotifications; await AwaitProjectSavesAsync(); if (lastSaveError is not null) throw new IOException("Could not save project.", lastSaveError); }
    private void NotifyInstrumentState()
    {
        OnPropertyChanged(nameof(CanAddInstrumentalTrack)); OnPropertyChanged(nameof(CanOpenInstrumentalEditor)); OnPropertyChanged(nameof(HasPendingSaves));
        AddPianoTrackCommand.NotifyCanExecuteChanged(); ViewArrangementCommand.NotifyCanExecuteChanged(); KeysMappingCommand.NotifyCanExecuteChanged();
        NotifyEditingState();
        NotifyCommandState();
        OnPropertyChanged(nameof(IsInstrumentalTransportBlocked));
        PublishInstrumentTimeline();
    }
    private int? InstrumentTimestamp(double requested, int subdivision, bool moving)
    {
        if (Waveform is null || Project is null || !double.IsFinite(requested) || requested < 0 || requested >= Waveform.Duration.TotalMilliseconds) return null;
        var time = moving ? BeatGridCalculator.GetNearestTimestamp(Project.UninheritedPoints, subdivision, requested, Waveform.Duration.TotalMilliseconds)
            : BeatGridCalculator.GetContainingInterval(Project.UninheritedPoints, subdivision, requested, Waveform.Duration.TotalMilliseconds) is { } interval
                ? (int?)Math.Round(interval.StartMilliseconds, MidpointRounding.AwayFromZero) : null;
        return time is >= 0 && time < Waveform.Duration.TotalMilliseconds ? time : null;
    }
    private void InstrumentResult(InstrumentalTrackContext context, Guid request, bool changed, Guid? selected, string? error = null)
    {
        if (changed) { instrumentRevision++; QueueSave(); QueuePlaybackUpdate(); NotifyHistoryState(); }
        messenger?.Send(new InstrumentalEditResultMessage(context, request, changed, selected, error));
    }
    private bool CanApplyInstrumentNotes(InstrumentalTrack track, IReadOnlyList<InstrumentalNoteSnapshot> desired)
    {
        if (IsModalImportBusy || Waveform is null || desired.Any(n => n.Id == Guid.Empty || !InstrumentalKeys.TryGetIndex(n.Key, out _)) || desired.Select(n => n.Id).Distinct().Count() != desired.Count) return false;
        var before = NoteSnapshots(track).ToDictionary(n => n.Id);
        var protectedNotes = before.Values.Where(n => n.IsReadOnly || n.Timestamp < 0 || n.Timestamp >= Waveform.Duration.TotalMilliseconds).ToArray();
        if (protectedNotes.Any(n => !desired.Contains(n)) || desired.Any(n =>
            (n.IsReadOnly || n.Timestamp < 0 || n.Timestamp >= Waveform.Duration.TotalMilliseconds) &&
            (!before.TryGetValue(n.Id, out var oldNote) || n != oldNote))) return false;
        return !desired.Any(note => note.Timestamp < 0 && !note.IsReadOnly) &&
            desired.Select(note => (note.Key, note.Timestamp)).Distinct().Count() == desired.Count;
    }

    private bool TryApplyInstrumentNotes(InstrumentalTrack track, IReadOnlyList<InstrumentalNoteSnapshot> desired)
    {
        if (!CanApplyInstrumentNotes(track, desired)) return false;
        var old = track.Notes.ToDictionary(InstrumentNoteId);
        var desiredIds = desired.Select(note => note.Id).ToHashSet();
        var replacement = new InstrumentalNote[desired.Count];
        for (var index = 0; index < desired.Count; index++)
        {
            var snapshot = desired[index];
            if (!old.TryGetValue(snapshot.Id, out var note) &&
                (!detachedInstrumentNotes.TryGetValue(snapshot.Id, out var retained) || !retained.TryGetTarget(out note)))
                note = new InstrumentalNote();
            note.Key = snapshot.Key;
            note.Timestamp = snapshot.Timestamp;
            note.IsReadOnly = snapshot.IsReadOnly;
            replacement[index] = note;
        }
        if (!track.TryReplaceNotes(replacement)) return false;
        foreach (var (id, note) in old)
        {
            if (desiredIds.Contains(id)) continue;
            instrumentNoteIds.Remove(note);
            instrumentEventIds.Remove(id);
            detachedInstrumentNotes[id] = new(note);
        }
        if (detachedInstrumentNotes.Count > 4096)
            foreach (var id in detachedInstrumentNotes.Where(pair => !pair.Value.TryGetTarget(out _)).Select(pair => pair.Key).ToArray())
                detachedInstrumentNotes.Remove(id);
        for (var index = 0; index < replacement.Length; index++)
        {
            instrumentNoteIds[replacement[index]] = desired[index].Id;
            detachedInstrumentNotes.Remove(desired[index].Id);
        }
        return true;
    }
    private Task pendingNoteHistoryCommit = Task.CompletedTask;
    private bool stagingNoteHistory;

    private void CommitInstrumentNotes(InstrumentalTrack track, InstrumentalTrackContext context, Guid request,
        IReadOnlyList<InstrumentalNoteSnapshot> desired, IReadOnlyList<Guid> affected)
    {
        if (stagingNoteHistory || replayingHistory) return;
        pendingNoteHistoryCommit = CommitInstrumentNotesAsync(track, context, request, desired, affected);
    }

    private async Task CommitInstrumentNotesAsync(InstrumentalTrack track, InstrumentalTrackContext context, Guid request,
        IReadOnlyList<InstrumentalNoteSnapshot> desired, IReadOnlyList<Guid> affected)
    {
        var before = NoteSnapshots(track);
        if (before.SequenceEqual(desired)) { PublishInstrumentTransaction(context, request, false, affected, null); return; }
        ProjectHistoryChange? change = null;
        try
        {
            var preparation = PrepareNoteHistoryAsync(track, before, desired, affected);
            stagingNoteHistory = !preparation.IsCompleted;
            if (stagingNoteHistory) NotifyEditingState();
            change = await preparation;
            var entry = new ProjectHistoryEntry([change]);
            if (!history.CanRetain(entry.EstimatedBytes))
            {
                PublishInstrumentTransaction(context, request, false, [], "There is too much note history to record the edit.");
                return;
            }
            if (ActiveInstrument(context) != track || !NoteSnapshots(track).SequenceEqual(before) || !TryApplyInstrumentNotes(track, desired))
            {
                PublishInstrumentTransaction(context, request, false, [], "Choose valid notes inside the song without overlapping key/time pairs.");
                return;
            }
            history.Record(entry);
            change = null;
            PublishInstrumentTransaction(context, request, true, affected, null);
        }
        catch (Exception error)
        {
            PublishInstrumentTransaction(context, request, false, [], error.Message);
        }
        finally
        {
            change?.Release?.Invoke();
            if (stagingNoteHistory)
            {
                stagingNoteHistory = false;
                NotifyEditingState();
            }
        }
    }
    private void PublishInstrumentTransaction(InstrumentalTrackContext context, Guid request, bool changed, IReadOnlyList<Guid> affected, string? error)
    {
        if (changed) { instrumentRevision++; QueueSave(); QueuePlaybackUpdate(); NotifyHistoryState(); }
        var liveIds = ActiveInstrument(context) is { } track ? track.Notes.Select(InstrumentNoteId).ToHashSet() : [];
        var ids = affected.Where(liveIds.Contains).ToArray();
        messenger?.Send(new InstrumentalEditResultMessage(context, request, changed, ids.Length > 0 ? ids[0] : null, error) { SelectedNoteIds = Array.AsReadOnly(ids) });
    }
    private void PlaceInstrumentNote(PlaceInstrumentalNoteRequestedMessage m)
    {
        if (ActiveInstrument(m.Context) is not { } track) return;
        var time = InstrumentTimestamp(m.RequestedMilliseconds, m.Subdivision, false);
        if (time is null || !InstrumentalKeys.TryGetIndex(m.Key, out _))
        { InstrumentResult(m.Context, m.RequestId, false, null, "Choose a valid key and time inside the song."); return; }
        var existing = track.Notes.FirstOrDefault(n => n.Key == m.Key && n.Timestamp == time);
        if (existing is not null) { InstrumentResult(m.Context, m.RequestId, false, InstrumentNoteId(existing)); return; }
        var id = Guid.NewGuid();
        CommitInstrumentNotes(track, m.Context, m.RequestId, [.. NoteSnapshots(track), new(id, m.Key, time.Value)], [id]);
    }
    private void MoveInstrumentNote(MoveInstrumentalNoteRequestedMessage m)
    {
        if (ActiveInstrument(m.Context) is not { } track) return;
        var note = track.Notes.FirstOrDefault(n => InstrumentNoteId(n) == m.NoteId);
        var time = InstrumentTimestamp(m.RequestedMilliseconds, m.Subdivision, true);
        if (note is null || time is null || !InstrumentalKeys.TryGetIndex(m.Key, out _))
        { InstrumentResult(m.Context, m.RequestId, false, m.NoteId, "Choose a valid key and time inside the song."); return; }
        if (note.Key == m.Key && note.Timestamp == time) { InstrumentResult(m.Context, m.RequestId, false, m.NoteId); return; }
        CommitInstrumentNotes(track, m.Context, m.RequestId, NoteSnapshots(track).Select(n => n.Id == m.NoteId ? n with { Key = m.Key, Timestamp = time.Value } : n).ToArray(), [m.NoteId]);
    }
    private void RemoveInstrumentNote(RemoveInstrumentalNoteRequestedMessage m)
    {
        if (ActiveInstrument(m.Context) is not { } track) return;
        var note = track.Notes.FirstOrDefault(n => InstrumentNoteId(n) == m.NoteId);
        if (note is null) { InstrumentResult(m.Context, m.RequestId, false, null, "Note no longer exists."); return; }
        CommitInstrumentNotes(track, m.Context, m.RequestId, NoteSnapshots(track).Where(n => n.Id != m.NoteId).ToArray(), [m.NoteId]);
    }

}
