using CommunityToolkit.Mvvm.Input;
using Hitbench.Core.Entities;
using Hitbench.Resources.DataModels;
namespace Hitbench.ViewModels.Shell;
public partial class WorkstationPageVM
{
    private bool trackAppearancePending;
    private Track? trackAppearanceTarget;
    internal void CancelTrackAppearance(Track track)
    {
        if (ReferenceEquals(trackAppearanceTarget, track)) trackAppearanceCancellation?.Cancel();
    }
    private CancellationTokenSource? trackAppearanceCancellation;
    private Task? trackAppearanceTask;
    private bool CanChangeTrackColor(Track? track)=>!trackAppearancePending && !IsTrackRenamePending && trackAppearanceDialog is not null && CanEditTracks && track is not null && CanInteractWithTrack(track);
    [RelayCommand(CanExecute=nameof(CanChangeTrackColor))]
    private Task ChangeTrackColorAsync(Track track)
    {
        if (!CanChangeTrackColor(track)) return Task.CompletedTask;
        return trackAppearanceTask = ChangeTrackAppearanceCoreAsync(track, isNewTrack: false);
    }

    internal bool CanEditConfiguredTrackAppearance(Guid ownerToken) =>
        OwnsSampleConfiguration(ownerToken) && configuringSampleTrack is { } track &&
        !trackAppearancePending && !IsTrackRenamePending && CanEditTracks && CanInteractWithTrack(track);

    internal bool TrySetConfiguredTrackName(Guid ownerToken, string name)
    {
        if (!CanEditConfiguredTrackAppearance(ownerToken) || configuringSampleTrack is not { } track) return false;
        if (GetConfiguredTrackDisplayName(track) == name) return true;
        if (track is InstrumentalTrack { FolderName.Length: > 0 } instrument && sampleFiles is not null)
            QueueInstrumentFolderRename(instrument, name, showPreview: true);
        else
            SetTrackName(track, name);
        return true;
    }

    internal bool TrySetConfiguredTrackColor(Guid ownerToken, string color)
    {
        if (!CanEditConfiguredTrackAppearance(ownerToken) || configuringSampleTrack is not { } track ||
            !RgbColor.TryParse(color, out var rgb)) return false;
        var normalized = rgb.ToHex();
        if (track.Color != normalized)
            ApplyTrackAppearance(track, track.Name, normalized);
        return true;
    }

    internal string GetConfiguredTrackDisplayName(Track track) =>
        track is InstrumentalTrack instrument && folderNamesPending.TryGetValue(instrument, out var pending) && pending.ShowPreview
            ? pending.Name : track.Name;

    private void ApplyTrackAppearance(Track track, string name, string? color, bool recordHistory = true)
    {
        var before = (track.Name, track.Color);
        track.Name = name;
        track.Color = color;
        if (recordHistory && before != (name, color))
            RecordTrackSetting(() => (track.Name, track.Color), value => (track.Name, track.Color) = value,
                before, (name, color));
        if (track is InstrumentalTrack) { instrumentRevision++; PublishInstrumentSnapshot(); }
        NotifyTrackPresentation();
        QueueSave();
    }

    private void NotifyTrackAppearanceState()
    {
        OnPropertyChanged(nameof(CanAddTrack));
        OnPropertyChanged(nameof(CanAddInstrumentalTrack));
        OnPropertyChanged(nameof(CanImportMidi));
        AddSampleTrackCommand.NotifyCanExecuteChanged();
        AddPianoTrackCommand.NotifyCanExecuteChanged();
        ImportMidiCommand.NotifyCanExecuteChanged();
        NotifyBeatmapImportCommand();
        BeginTrackRenameCommand.NotifyCanExecuteChanged();
        ChangeTrackColorCommand.NotifyCanExecuteChanged();
        NotifyHistoryState();
    }

    private async Task ChangeTrackAppearanceCoreAsync(Track track, bool isNewTrack)
    {
        var project = Project;
        var generation = loadGeneration;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(loadCancellation?.Token ?? CancellationToken.None);
        trackAppearanceTarget = isNewTrack ? null : track;
        trackAppearanceCancellation = cancellation;
        trackAppearancePending = true;
        try
        {
            NotifyTrackAppearanceState();
            var result = await trackAppearanceDialog!.RequestAsync(new(track.Color, tracks.IndexOf(track)) { Name = track.Name }, cancellation.Token);
            var canApply = isNewTrack ? tracks.Contains(track) : CanInteractWithTrack(track);
            if (cancellation.IsCancellationRequested || result is null || !CanEditTracks || deactivated ||
                generation != loadGeneration || !ReferenceEquals(project, Project) || !canApply) return;
            string? color=null;
            if(result.Color is not null)
            {
                if(!RgbColor.TryParse(result.Color,out var rgb))throw new InvalidOperationException("Invalid track color.");
                color=rgb.ToHex();
            }
            var name = result.Name ?? track.Name;
            if(track.Color==color && track.Name==name)return;
            if (track.Name != name && track is InstrumentalTrack { FolderName.Length: > 0 } instrument && sampleFiles is not null)
            {
                await SettleInstrumentalEditorAsync();
                await SettleSampleManagerAsync();
                await SettleInstrumentalFoldersAsync();
                await DrainProjectSaveQueueAsync();
                if (cancellation.IsCancellationRequested || deactivated || generation != loadGeneration || !ReferenceEquals(project, Project) || !CanInteractWithTrack(track)) return;
                await RenameInstrumentFolderAsync(instrument, name, new(color) { Name = name }, () => cancellation.IsCancellationRequested);
                return;
            }
            ApplyTrackAppearance(track, name, color, recordHistory: !isNewTrack);
        }
        catch(OperationCanceledException) when(cancellation.IsCancellationRequested) { }
        catch(Exception error){ if(!deactivated && generation==loadGeneration)ErrorMessage=error.Message; }
        finally
        {
            trackAppearanceTarget = null;
            trackAppearanceCancellation = null;
            trackAppearancePending = false;
            NotifyTrackAppearanceState();
        }
    }
}
