using System.IO;
using Hitbench.Core.Entities;
using CommunityToolkit.Mvvm.Messaging;
using Hitbench.Resources.DataModels;
using Hitbench.Resources.Messages;
using Hitbench.Services.FileSystem;
using Hitbench.Services.ProjectFiles;
using Hitbench.Services.ProjectHistory;

namespace Hitbench.ViewModels.Shell;

public partial class WorkstationPageVM
{
    private bool fileHistoryBusy;
    private bool unresolvedFileHistory;

    private ProjectSampleTransaction? CreateSampleTransaction() =>
        projectPath is { } path && projectFiles is not null && sampleFiles is SampleFileService
            ? new(path) : null;

    private async Task<bool> CommitFileBackedProjectEditAsync(ProjectHistoryEntry entry, CancellationToken token)
    {
        try
        {
            if (!history.CanRetain(entry.EstimatedBytes))
                throw new IOException("There is too much project history to record the edit.");
            if (!await ApplyFileBackedProjectEditAsync(entry, undo: false, token))
            {
                entry.Files?.Release();
                return false;
            }
            history.Record(entry);
            PublishProjectHistoryEdit(entry);
            return true;
        }
        catch
        {
            entry.Files?.Release();
            throw;
        }
    }

    private async Task<bool> ApplyFileBackedProjectEditAsync(ProjectHistoryEntry entry, bool undo, CancellationToken token)
    {
        if (fileHistoryBusy || projectFiles is null || Project is not { } project || entry.Files is not { } files)
            return false;

        CommitPendingZoom();
        fileHistoryBusy = true;
        NotifyEditingState();
        try
        {
            await AwaitProjectSavesAsync();
            if (lastSaveError is not null) throw new IOException("Could not save project.", lastSaveError);
            token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(Project, project) || entry.TryPrepare(undo, tracks) is not { } apply) return false;
            pendingPlayCancellation?.Cancel();
            await playback.PauseAsync(token);
            RefreshPlayback();
            await FlushPlaybackUpdatesAsync();
            token.ThrowIfCancellationRequested();
            apply();
            var timestamp = GetEditTimestamp();
            try
            {
                await files.CommitAsync(projectFiles, ProjectDataSerializer.Serialize(project, timestamp), undo, token);
            }
            catch
            {
                entry.TryPrepare(!undo, tracks)?.Invoke();
                unresolvedFileHistory = files.NeedsRecovery;
                throw;
            }
            project.LastChanged = latestRequestedLastChanged = timestamp;
            lastSaveError = null;
            SaveError = null;
            return true;
        }
        finally
        {
            fileHistoryBusy = false;
            NotifyEditingState();
        }
    }

    private async Task RefreshHistorySamplesAsync()
    {
        if (sampleFiles is null || projectPath is not { } path) return;
        try
        {
            var files = await sampleFiles.ListAsync(path, CancellationToken.None);
            RefreshAvailableSamples(files, initializeSelections: false);
            if (messenger is not null && SampleManagementContext is { } context)
                messenger.Send(new Hitbench.Resources.Messages.ProjectSamplesChangedMessage(context, files, reloadSamples: true, historyReplay: true));
        }
        catch (Exception error) { ErrorMessage = error.Message; }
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
        PublishNodeChange(queueUpdates: entry.Files is null);
        if (entry.Files is not null) QueuePlaybackUpdate(forceReload: true);
    }
}
