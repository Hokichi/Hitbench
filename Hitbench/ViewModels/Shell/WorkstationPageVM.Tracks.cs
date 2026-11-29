using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Hitbench.Core.Entities;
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
        Project!.Tracks.Add(track);
        tracks.Add(track);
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
            var wasSelected = ReferenceEquals(SelectedTrack, track);
            CancelTrackRename(track); trackExtents.Remove(track);
            if (ReferenceEquals(configuringSampleTrack, track)) ResetSampleConfiguration();
            project.Tracks.Remove(track);
            tracks.Remove(track);
            NotifyTrackPresentation(); NotifyTrackAuditionState();
            if (wasSelected) SelectedTrack = tracks.Count == 0 ? null : tracks[Math.Min(removedIndex, tracks.Count - 1)];
            history.RemoveTrack(track);
            if (track is InstrumentalTrack instrument && instrumentHistories.Remove(instrument, out var retainedHistory))
            { retainedHistory.Changed -= PublishInstrumentSnapshot; retainedHistory.Clear(); }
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
        track.UsesDefaultSample = false;
        track.SelectedSampleFileName = sampleTrackFiles.FirstOrDefault(name =>
            string.Equals(name, fileName, StringComparison.OrdinalIgnoreCase)) ?? fileName;
        foreach (var sample in track.Samples) sample.FileName = track.SelectedSampleFileName;
        RefreshDefaultTrackState();
        QueuePlaybackUpdate();
        QueueSave();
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
        history.RecordPlacement(track, sample, track.Samples.Count - 1);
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
        history.RecordRemoval(track, sample, index);
        PublishNodeChange();
        return true;
    }

    public void SetTrackName(Track track, string name)
    {
        if (!CanEditTracks || !CanInteractWithTrack(track)) return;
        if (track is InstrumentalTrack instrument && instrument.FolderName.Length > 0 && sampleFiles is not null)
        { QueueInstrumentFolderRename(instrument, name); return; }
        if (string.Equals(track.Name, name, StringComparison.Ordinal)) return;
        track.Name = name;
        NotifyTrackPresentation();
        QueueSave();
        instrumentRevision++; PublishInstrumentSnapshot();
    }

    public void SetTrackSampleType(Track track, Hitbench.Core.Enums.SampleType value)
    {
        if (track is InstrumentalTrack) return;
        if (!CanEditTracks || !tracks.Contains(track) || !Enum.IsDefined(value) || track.SampleType == value) return;
        track.SampleType = value;
        RefreshDefaultTrackState(); if (track.UsesDefaultSample) QueuePlaybackUpdate(); QueueSave();
    }

    public void SetTrackAddition(Track track, string value)
    {
        if (track is InstrumentalTrack) return;
        if (!CanEditTracks || !tracks.Contains(track) || !Track.AdditionOptions.Contains(value) || track.Addition == value) return;
        track.Addition = value;
        RefreshDefaultTrackState(); if (track.UsesDefaultSample) QueuePlaybackUpdate(); QueueSave();
    }

    public void SetTrackVolume(Track track, int volume)
    {
        if (!CanEditTracks || !CanInteractWithTrack(track)) return;
        var next = Math.Clamp(volume, 5, 200);
        if (track.Volume == next) return;
        track.Volume = next;
        QueuePlaybackUpdate();
        QueueSave();
        instrumentRevision++; PublishInstrumentSnapshot();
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
        Project.Tracks.RemoveAt(oldIndex); Project.Tracks.Insert(finalIndex, track);
        tracks.Move(oldIndex, finalIndex); PublishInstrumentSnapshot(); NotifyTrackPresentation(); NotifyTrackAuditionState(); QueueSave(); return true;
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
        IsTrackRenamePending = true; NotifyTrackCommands();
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
        finally { TrackNameDraft = track.Name; IsTrackRenamePending = false; NotifyTrackCommands(); }
    }

}
