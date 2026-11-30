using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Hitbench.Core.Entities;
using Hitbench.Services.ProjectHistory;
using Hitbench.Services;
using Hitbench.Services.FileSystem;
using Hitbench.Services.Ui;
using Hitbench.Services.Dialogs;
using Hitbench.Services.ProjectFiles;
using Hitbench.Resources.Messages;
using CommunityToolkit.Mvvm.Messaging;
using System.Collections.ObjectModel;
using System.IO;

using Hitbench.Core.Constants;
using Hitbench.Resources.DataModels;

namespace Hitbench.ViewModels.Shell;

public partial class WorkstationPageVM
{
    [RelayCommand(CanExecute = nameof(CanAddTrack))]
    private void AddSampleTrack()
    {
        if (!CanAddTrack) return;
        AddSampleTrackCore(null);
    }

    private void AddSampleTrackCore(string? fileName)
    {
        AddTrackAndPrompt(new Track { Name = GetNewTrackName(), SelectedSampleFileName = fileName, UsesDefaultSample = fileName is null });
    }

    [RelayCommand(CanExecute = nameof(CanAddInstrumentalTrack))]
    private void AddPianoTrack()
    {
        if (!CanAddInstrumentalTrack) return;
        AddTrackAndPrompt(new InstrumentalTrack { Name = GetNewTrackName() });
    }

    private void AddTrackAndPrompt(Track track)
    {
        var index = tracks.Count;
        InsertHistoryTrack(index, track);
        history.Record(new([TrackPositionChange(track, -1, index)]));
        NotifyHistoryState();
        SelectedTrack = track;
        NotifyTrackPresentation();
        NotifyTrackAuditionState();
        QueueSave();

        if (trackAppearanceDialog is not null)
            trackAppearanceTask = ChangeTrackAppearanceCoreAsync(track, isNewTrack: true);
    }

    private string GetNewTrackName()
    {
        const string name = "New Track";
        var names = tracks.Select(track => track.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!names.Contains(name)) return name;
        var suffix = System.Numerics.BigInteger.Zero;
        foreach (var existing in names)
            if (existing.StartsWith(name + " (", StringComparison.OrdinalIgnoreCase) && existing.EndsWith(')') &&
                System.Numerics.BigInteger.TryParse(existing.AsSpan(name.Length + 2, existing.Length - name.Length - 3),
                    System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var value))
                suffix = System.Numerics.BigInteger.Max(suffix, value);
        return name + " (" + (suffix + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + ")";
    }

    [RelayCommand]
    private Task RemoveTrackAsync(Track track)
    {
        if (!CanRemoveTrack || !CanInteractWithTrack(track)) return Task.CompletedTask;
        activeRemoval = RemoveTrackCoreAsync(track);
        return activeRemoval;
    }

    private Track? trackBeingRemovedFromConfiguration;

    internal bool IsConfigurationRemoval(Track track) => ReferenceEquals(track, trackBeingRemovedFromConfiguration);

    private async Task RemoveTrackCoreAsync(Track track)
    {
        var project = Project;
        var generation = loadGeneration;
        if (ReferenceEquals(track, configuringSampleTrack)) trackBeingRemovedFromConfiguration = track;
        removalBusy = true;
        NotifyHistoryState();
        OnPropertyChanged(nameof(CanRemoveTrack));
        OnPropertyChanged(nameof(CanImportSample));
        OnPropertyChanged(nameof(CanPlaceSamples));
        try
        {
            if ((track.Samples.Count > 0 || track is InstrumentalTrack { Notes.Count: >0 }) && !await trackRemovalDialog!.ConfirmAsync(loadCancellation?.Token ?? CancellationToken.None)) return;
            if (deactivated || generation != loadGeneration || !ReferenceEquals(Project, project) ||
                project is null || !tracks.Contains(track)) return;
            if (track is InstrumentalTrack instrumentTrack && activeInstrumentContext is { } context && context.TrackId == InstrumentId(instrumentTrack))
            {
                await SettleInstrumentalEditorAsync();
                await DrainProjectSaveQueueAsync();
                if (deactivated || generation != loadGeneration || !ReferenceEquals(Project, project) || !tracks.Contains(track)) return;
            }
            var removedIndex = tracks.IndexOf(track);
            DetachHistoryTrack(track, removedIndex);
            history.Record(new([TrackPositionChange(track, removedIndex, -1)]));
            NotifyTrackPresentation(); NotifyTrackAuditionState();
            PruneNodeSelection();
            NotifyHistoryState();
            QueuePlaybackUpdate();
            QueueSave();
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { ErrorMessage = error.Message; }
        finally
        {
            trackBeingRemovedFromConfiguration = null;
            removalBusy = false;
            NotifyHistoryState();
            OnPropertyChanged(nameof(CanRemoveTrack));
            OnPropertyChanged(nameof(CanImportSample));
            OnPropertyChanged(nameof(CanPlaceSamples));
        }
    }

    public void SelectSample(Track track, string fileName)
    {
        if (track is InstrumentalTrack) return;
        if (!CanSelectTrackSample || !tracks.Contains(track) || string.IsNullOrWhiteSpace(fileName) ||
            sampleFiles is not null && !sampleTrackFiles.Any(name => string.Equals(name, fileName, StringComparison.OrdinalIgnoreCase))) return;
        if (!track.UsesDefaultSample && string.Equals(track.SelectedSampleFileName, fileName, StringComparison.OrdinalIgnoreCase)) return;
        var selected = sampleTrackFiles.FirstOrDefault(name =>
            string.Equals(name, fileName, StringComparison.OrdinalIgnoreCase)) ?? fileName;
        if (!ChangeTrackSample(track, selected, useDefault: false)) return;
        RefreshDefaultTrackState();
        QueuePlaybackUpdate();
        QueueSave();
    }

    private bool ChangeTrackSample(Track track, string? selected, bool useDefault)
    {
        var settings = (track.SelectedSampleFileName, track.UsesDefaultSample);
        var next = (selected, useDefault);
        var replacement = selected ?? string.Empty;
        var changes = new List<ProjectHistoryChange>
        {
            ValueChange(() => (track.SelectedSampleFileName, track.UsesDefaultSample),
                value => (track.SelectedSampleFileName, track.UsesDefaultSample) = value, settings, next)
        };
        foreach (var node in track.Samples)
            if (node.FileName != replacement)
                changes.Add(ValueChange(() => node.FileName, value => node.FileName = value, node.FileName, replacement));
        var entry = new ProjectHistoryEntry(changes);
        if (!history.CanRetain(entry.EstimatedBytes))
            return RejectPaste("There is too much sample history to record the edit.");
        (track.SelectedSampleFileName, track.UsesDefaultSample) = next;
        foreach (var node in track.Samples) node.FileName = replacement;
        history.Record(entry);
        return true;
    }

    private void RecordTrackSetting<T>(Func<T> read, Action<T> write, T before, T after)
    {
        history.Record(new([ValueChange(read, write, before, after)]));
        NotifyHistoryState();
    }

    public bool PlaceSample(Track track, double leftBoundaryMilliseconds)
    {
        if (!CanPlaceSamples || !CanEditTrackGrid(track) || !double.IsFinite(leftBoundaryMilliseconds) ||
            leftBoundaryMilliseconds < 0 || leftBoundaryMilliseconds >= Waveform!.Duration.TotalMilliseconds ||
            leftBoundaryMilliseconds > int.MaxValue) return false;
        var timestamp = (int)Math.Round(leftBoundaryMilliseconds, MidpointRounding.AwayFromZero);
        var existing = track.Samples.LastOrDefault(node => node.Timestamp == timestamp);
        if (existing is not null) return SelectNode(track, existing, false);
        if (!CanCreateSampleNodes) return false;
        var fileName = NodeFileForTrack(track);
        if (fileName is null) return false;
        var sample = new Sample
        {
            FileName = fileName,
            Timestamp = (int)Math.Round(leftBoundaryMilliseconds, MidpointRounding.AwayFromZero)
        };
        track.Samples.Add(sample);
        RecordNodeHistory([new(track, sample, track.Samples.Count - 1, NodeHistoryOperation.Placement)]);
        PublishNodeChange();
        SelectNode(track, sample, false);
        return true;
    }

    public bool RemoveSample(Track track, Sample sample)
    {
        if (!CanPlaceSamples || !CanEditTrackGrid(track)) return false;
        var index = track.Samples.FindIndex(node => ReferenceEquals(node, sample));
        if (index < 0) return false;
        track.Samples.RemoveAt(index);
        RecordNodeHistory([new(track, sample, index, NodeHistoryOperation.Removal)]);
        PublishNodeChange();
        return true;
    }

    public void SetTrackName(Track track, string name)
    {
        if (!CanEditTracks || !CanInteractWithTrack(track)) return;
        if (track is InstrumentalTrack instrument && instrument.FolderName.Length > 0 && sampleFiles is not null)
        { QueueInstrumentFolderRename(instrument, name); return; }
        if (string.Equals(track.Name, name, StringComparison.Ordinal)) return;
        var before = track.Name;
        track.Name = name;
        RecordTrackSetting(() => track.Name, value => track.Name = value, before, name);
        NotifyTrackPresentation();
        QueueSave();
        instrumentRevision++; PublishInstrumentSnapshot();
    }

    public void SetTrackSampleType(Track track, Hitbench.Core.Enums.SampleType value)
    {
        if (track is InstrumentalTrack) return;
        if (!CanEditTracks || !tracks.Contains(track) || !Enum.IsDefined(value) || track.SampleType == value) return;
        var before = track.SampleType;
        track.SampleType = value;
        RecordTrackSetting(() => track.SampleType, next => track.SampleType = next, before, value);
        RefreshDefaultTrackState(); if (track.UsesDefaultSample) QueuePlaybackUpdate(); QueueSave();
    }

    public void SetTrackAddition(Track track, string value)
    {
        if (track is InstrumentalTrack) return;
        if (!CanEditTracks || !tracks.Contains(track) || !Track.AdditionOptions.Contains(value) || track.Addition == value) return;
        var before = track.Addition;
        track.Addition = value;
        RecordTrackSetting(() => track.Addition, next => track.Addition = next, before, value);
        RefreshDefaultTrackState(); if (track.UsesDefaultSample) QueuePlaybackUpdate(); QueueSave();
    }

    public void SetTrackVolume(Track track, int volume)
    {
        if (!CanEditTracks || !CanInteractWithTrack(track)) return;
        var next = Math.Clamp(volume, 5, 200);
        if (track.Volume == next) return;
        var before = track.Volume;
        track.Volume = next;
        QueuePlaybackUpdate();
        if (!ReferenceEquals(volumeEditTrack, track))
        {
            RecordTrackSetting(() => track.Volume, value => track.Volume = value, before, next);
            QueueSave();
        }
        instrumentRevision++; PublishInstrumentSnapshot();
    }

    private Track? volumeEditTrack;
    private int volumeEditStart;

    internal bool BeginTrackVolumeEdit(Track track)
    {
        if (volumeEditTrack is not null || !CanEditTracks || !CanInteractWithTrack(track)) return false;
        volumeEditTrack = track;
        volumeEditStart = track.Volume;
        NotifyHistoryState();
        return true;
    }

    internal void EndTrackVolumeEdit(Track track, bool commit)
    {
        if (!ReferenceEquals(volumeEditTrack, track)) return;
        volumeEditTrack = null;
        if (track.Volume != volumeEditStart)
        {
            if (commit)
            {
                RecordTrackSetting(() => track.Volume, value => track.Volume = value, volumeEditStart, track.Volume);
                QueueSave();
            }
            else
            {
                track.Volume = volumeEditStart;
                instrumentRevision++;
                NotifyTrackPresentation();
                QueuePlaybackUpdate();
            }
        }
        NotifyHistoryState();
    }

    private Track? selectedTrack;
    public Track? SelectedTrack
    {
        get => selectedTrack;
        set
        {
            if (value is not null && !tracks.Contains(value)) return;
            if (SetProperty(ref selectedTrack, value)) NotifyNodeEditingState();
        }
    }
    public ObservableCollection<Track> Tracks => tracks;
    private readonly ObservableCollection<Track> tracks = [];
    private bool removalBusy;
    private Task? activeRemoval;
    private void InitializeLoadedTracks(ProjectData project)
    {
                tracks.Clear();
                foreach (var track in project.Tracks)
                {
                    if(track is not InstrumentalTrack && !track.UsesDefaultSample) track.SelectedSampleFileName ??= track.Samples.FirstOrDefault()?.FileName;
                    tracks.Add(track);
                }
                NotifyTrackPresentation(); NotifyTrackAuditionState();
    }
    private void NotifyTrackCommands()
    {
        ChangeTrackColorCommand.NotifyCanExecuteChanged();
        if (!IsInteractionReady && RenamingTrack is {} editing) { RenamingTrack = null; TrackNameDraft = editing.Name; }
        MoveTrackUpCommand.NotifyCanExecuteChanged(); MoveTrackDownCommand.NotifyCanExecuteChanged();
        ToggleTrackCollapsedCommand.NotifyCanExecuteChanged(); BeginTrackRenameCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanToggleTracksCollapsed));
        ToggleTrackMutesCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanToggleTrackMutes));

        IncreaseTrackHeightCommand.NotifyCanExecuteChanged();
        DecreaseTrackHeightCommand.NotifyCanExecuteChanged();
        ToggleTracksCollapsedCommand.NotifyCanExecuteChanged();
        AddSampleTrackCommand.NotifyCanExecuteChanged();
        AddPianoTrackCommand.NotifyCanExecuteChanged();
    }
    private bool CanMoveTrack(Track? track) => CanPlaceSamples && !instrumentBusy && track is not null && CanInteractWithTrack(track);
    private bool CanMoveTrackUp(Track? track) => CanMoveTrack(track) && tracks.IndexOf(track!) > 0;
    private bool CanMoveTrackDown(Track? track) => CanMoveTrack(track) && tracks.IndexOf(track!) < tracks.Count - 1;
    [RelayCommand(CanExecute = nameof(CanMoveTrackUp))]
    private void MoveTrackUp(Track track) => MoveTrack(track, tracks.IndexOf(track) - 1);
    [RelayCommand(CanExecute = nameof(CanMoveTrackDown))]
    private void MoveTrackDown(Track track) => MoveTrack(track, tracks.IndexOf(track) + 1);
    public bool MoveTrack(Track track, int finalIndex)
    {
        if (!CanMoveTrack(track) || finalIndex < 0 || finalIndex >= tracks.Count || Project is null || !Project.Tracks.SequenceEqual(tracks)) return false;
        var oldIndex = tracks.IndexOf(track); if (oldIndex == finalIndex) return false;
        MoveHistoryTrack(track, oldIndex, finalIndex);
        history.Record(new([TrackPositionChange(track, oldIndex, finalIndex)]));
        NotifyTrackPresentation(); NotifyHistoryState(); QueueSave(); return true;
    }
    private ProjectHistoryChange TrackPositionChange(Track track, int before, int after) => new(undo =>
    {
        var from = undo ? after : before;
        var to = undo ? before : after;
        if (Project is null || !Project.Tracks.SequenceEqual(tracks) || tracks.IndexOf(track) != from ||
            to >= tracks.Count + (from < 0 ? 1 : 0)) return null;
        return () =>
        {
            if (from < 0) InsertHistoryTrack(to, track);
            else if (to < 0) DetachHistoryTrack(track, from);
            else MoveHistoryTrack(track, from, to);
        };
    }, track, AffectsTrackCollection: true, RemovesTrackOnUndo: before < 0 ? track : null,
        RemovesTrackOnRedo: after < 0 ? track : null);

    private ProjectHistoryChange TrackInsertionBatch(Track[] batch, int index) => new(undo =>
    {
        if (Project is null || !Project.Tracks.SequenceEqual(tracks)) return null;
        if (undo ? !tracks.Skip(index).Take(batch.Length).SequenceEqual(batch) :
            index > tracks.Count || batch.Any(tracks.Contains)) return null;
        return () =>
        {
            if (undo)
            {
                for (var i = batch.Length - 1; i >= 0; i--) DetachHistoryTrack(batch[i], index + i);
            }
            else
            {
                for (var i = 0; i < batch.Length; i++) InsertHistoryTrack(index + i, batch[i]);
            }
        };
    }, AffectsTrackCollection: true, RemovedTracksOnUndo: batch);

    private void InsertHistoryTrack(int index, Track track)
    {
        Project!.Tracks.Insert(index, track);
        tracks.Insert(index, track);
    }

    private void DetachHistoryTrack(Track track, int index)
    {
        CancelTrackRename(track);
        trackExtents.Remove(track);
        if (ReferenceEquals(configuringSampleTrack, track)) ResetSampleConfiguration();
        Project!.Tracks.RemoveAt(index);
        tracks.RemoveAt(index);
        if (ReferenceEquals(SelectedTrack, track))
            SelectedTrack = tracks.Count == 0 ? null : tracks[Math.Min(index, tracks.Count - 1)];
    }

    private void MoveHistoryTrack(Track track, int from, int to)
    {
        Project!.Tracks.RemoveAt(from);
        Project.Tracks.Insert(to, track);
        tracks.Move(from, to);
    }

    [ObservableProperty] private Track? renamingTrack;
    [ObservableProperty] private string trackNameDraft = string.Empty;
    [ObservableProperty] private bool isTrackRenamePending;
    private bool CanBeginTrackRename(Track? track) => CanPlaceSamples && !trackAppearancePending && track is not null && CanInteractWithTrack(track) && !IsTrackRenamePending && (RenamingTrack is null || ReferenceEquals(RenamingTrack, track));
    [RelayCommand(CanExecute = nameof(CanBeginTrackRename))]
    private void BeginTrackRename(Track track)
    {
        if (!CanBeginTrackRename(track)) return;
        TrackNameDraft = track.Name; RenamingTrack = track; NotifyTrackCommands();
    }
    public void CancelTrackRename(Track track)
    {
        if (!ReferenceEquals(RenamingTrack, track)) return;
        RenamingTrack = null; TrackNameDraft = track.Name; NotifyTrackCommands();
    }
    public async Task CommitTrackRenameAsync(Track track)
    {
        if (!ReferenceEquals(RenamingTrack, track) || IsTrackRenamePending) return;
        var name = TrackNameDraft; RenamingTrack = null;
        if (!CanPlaceSamples || !tracks.Contains(track) || track.Name == name) { TrackNameDraft = track.Name; return; }
        IsTrackRenamePending = true; NotifyTrackCommands(); NotifyHistoryState();
        var project = Project; var generation = loadGeneration;
        try
        {
            if (track is InstrumentalTrack { FolderName.Length: > 0 })
            {
                await SettleInstrumentalEditorAsync();
                await SettleSampleManagerAsync();
                await DrainProjectSaveQueueAsync();
            }
            if (deactivated || generation != loadGeneration || !ReferenceEquals(Project, project) || !tracks.Contains(track)) return;
            SetTrackName(track, name);
            await SettleInstrumentalFoldersAsync();
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { ErrorMessage = error.Message; }
        finally
        {
            TrackNameDraft = track.Name;
            IsTrackRenamePending = false;
            NotifyTrackCommands();
            NotifyHistoryState();
        }
    }

}
