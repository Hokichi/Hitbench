using System.IO;
using CommunityToolkit.Mvvm.Input;
using Hitbench.Core.Entities;
using Hitbench.Services.FileSystem;
using Hitbench.Services.ProjectHistory;

namespace Hitbench.ViewModels.Shell;

public partial class WorkstationPageVM
{
    private CancellationTokenSource? beatmapImportCancellation;
    private Task beatmapImportOperation = Task.CompletedTask;
    private bool IsBeatmapImportBusy => beatmapImportCancellation is not null;
    private bool IsModalImportBusy => IsMidiImportBusy || IsBeatmapImportBusy;

    public bool CanImportBeatmap => beatmapReader is not null && beatmapDialogs is not null &&
        projectFiles is not null && sampleFiles is SampleFileService && projectPath is not null &&
        CanEditTracks && Waveform?.Duration > TimeSpan.Zero && !HasMapsetFolderConflict &&
        !folderRenamesActive && !instrumentBusy && !managingSamples && !IsNodeEditBusy && !IsNodeDragActive &&
        !importBusy && !removalBusy && !settlingDrawers && !trackAppearancePending;

    [RelayCommand(CanExecute = nameof(CanImportBeatmap))]
    private Task ImportBeatmapAsync()
    {
        if (!CanImportBeatmap) return Task.CompletedTask;
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(loadCancellation?.Token ?? default);
        beatmapImportCancellation = cancellation;
        importBusy = true;
        NotifyModalImportState();
        beatmapImportOperation = RunBeatmapImportAsync(cancellation, Project!, projectPath!, loadGeneration,
            sampleSession, Waveform!.Duration.TotalMilliseconds);
        return beatmapImportOperation;
    }

    private void NotifyBeatmapImportCommand()
    {
        OnPropertyChanged(nameof(CanImportBeatmap));
        ImportBeatmapCommand.NotifyCanExecuteChanged();
    }

    private async Task CancelBeatmapImportAsync()
    {
        beatmapImportCancellation?.Cancel();
        await beatmapImportOperation;
    }

    private async Task RunBeatmapImportAsync(CancellationTokenSource cancellation, ProjectData project, string path,
        int generation, Guid session, double duration)
    {
        var token = cancellation.Token;
        var dialogs = beatmapDialogs!;
        bool IsCurrent() => !token.IsCancellationRequested && !deactivated && !IsReturning &&
            ReferenceEquals(beatmapImportCancellation, cancellation) && IsCurrentProject(path, project, generation) &&
            sampleSession == session && Waveform?.Duration.TotalMilliseconds == duration && !HasMapsetFolderConflict;

        try
        {
            if (project.ShowOsuImportWarning)
            {
                var neverShowAgain = await dialogs.ShowWarningAsync(token);
                if (neverShowAgain is null || !IsCurrent()) return;
                if (neverShowAgain.Value)
                {
                    project.ShowOsuImportWarning = false;
                    QueueSave();
                    await AwaitProjectSavesAsync();
                    if (lastSaveError is not null)
                    {
                        project.ShowOsuImportWarning = true;
                        throw new IOException("Could not save the beatmap import warning preference.", lastSaveError);
                    }
                    if (!IsCurrent()) return;
                }
            }

            var beatmapPath = await dialogs.PickFileAsync(project.BeatmapPath, token);
            if (beatmapPath is null || !IsCurrent()) return;
            pendingPlayCancellation?.Cancel();
            await playback.PauseAsync(token);
            RefreshPlayback();
            await SettleWorkstationDrawersAsync();
            if (!IsCurrent()) return;

            var proposed = await beatmapReader!.ReadAsync(beatmapPath, token);
            if (!IsCurrent()) return;
            var existingTracks = project.Tracks.ToArray();
            var existingNames = existingTracks.Select(track => track.Name).ToArray();
            bool CanCommit() => IsCurrent() && project.Tracks.SequenceEqual(existingTracks) &&
                project.Tracks.Select(track => track.Name).SequenceEqual(existingNames, StringComparer.Ordinal);

            var selection = await dialogs.SelectAsync(proposed, token);
            if (selection is null || !CanCommit()) return;
            var selected = selection.ToArray();
            var offered = proposed.ToHashSet(ReferenceEqualityComparer.Instance);
            if (selected.Length == 0 || selected.Any(track => !offered.Remove(track)))
                throw new InvalidDataException("The selected beatmap tracks are unavailable.");

            using var transaction = CreateSampleTransaction() ?? throw new InvalidOperationException("Project sample storage is unavailable.");
            var batch = await Task.Run(() => OHsBeatmapImportStager.StageAsync(transaction, beatmapPath, selected,
                existingNames, duration, token), token);

            Task<bool>? commit = null;
            await uiScheduler.InvokeAsync(() =>
            {
                if (!CanCommit()) return;
                var insertion = TrackInsertionBatch(batch, tracks.Count) with
                {
                    EstimatedBytes = ProjectHistoryEntry.EstimateNodeBytes(batch.Sum(track => track.Samples.Count))
                };
                commit = CommitFileBackedProjectEditAsync(new([insertion], Files: transaction.GetChanges()), token);
            }, token);
            if (commit is not null && await commit && IsCurrent())
            {
                SelectedTrack = batch[0];
                await FlushPlaybackUpdatesAsync();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (IsCurrent()) ErrorMessage = error.Message;
        }
        finally
        {
            if (ReferenceEquals(beatmapImportCancellation, cancellation))
            {
                beatmapImportCancellation = null;
                importBusy = false;
                NotifyModalImportState();
            }
            cancellation.Dispose();
        }
    }
}
