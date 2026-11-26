using CommunityToolkit.Mvvm.Input;
using Hitbench.Services;

namespace Hitbench.ViewModels.Shell;

public partial class WorkstationPageVM
{
    private readonly NodeHistoryManager history = new();

    public bool CanUndo => CanPlaceSamples && history.CanUndoForTracks(tracks.Where(CanInteractWithTrack).ToArray());
    public bool CanRedo => CanPlaceSamples && history.CanRedoForTracks(tracks.Where(CanInteractWithTrack).ToArray());

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo()
    {
        if (CanUndo && history.Undo(tracks)) PublishNodeChange();
    }

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo()
    {
        if (CanRedo && history.Redo(tracks)) PublishNodeChange();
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

    private void NotifyHistoryState()
    {
        NotifyTrackAuditionState();
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
        ResnapAllSamplesCommand.NotifyCanExecuteChanged();
    }
}
