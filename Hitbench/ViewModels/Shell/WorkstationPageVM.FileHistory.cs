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

    private void RegisterProjectSampleEditRequests()
    {
        messenger?.Register<ProjectSampleEditRequestedMessage>(this, (_, request) =>
        {
            if (deactivated || request.Context.ProjectPath != projectPath || request.Context.SessionId != sampleSession ||
                CreateSampleTransaction() is not { } transaction) return;
            request.Reply(ApplyProjectSampleEditAsync(request, transaction));
        });
    }

    private async Task<bool> ApplyProjectSampleEditAsync(ProjectSampleEditRequestedMessage request, ProjectSampleTransaction transaction)
    {
        using (transaction)
        {
            if (request.Sources is { } sources)
            {
                var result = await (sampleImports ?? new SampleImportBatch(sampleFiles!))
                    .ImportAsync(request.Context.ProjectPath, sources, request.CancellationToken, transaction);
                await FinishStagedImportAsync(transaction);
                if (result.Failures.Count > 0) ErrorMessage = string.Join(Environment.NewLine, result.Failures);
                return true;
            }

            if (request.FileName is not { } oldName) return false;
            var changes = new List<ProjectHistoryChange>();
            if (request.RenameTo is { } stem)
            {
                if (SampleFileNames.GetStemError(stem) is { } error) throw new ArgumentException(error);
                var slash = oldName.LastIndexOf('/');
                var renamed = oldName[..(slash + 1)] + stem + Path.GetExtension(oldName);
                await transaction.StageMoveAsync(oldName, renamed, directory: false, request.CancellationToken);
                changes.AddRange(SampleReferenceChanges(path =>
                    string.Equals(path, oldName, StringComparison.OrdinalIgnoreCase) ? renamed : path));
            }
            else
                await transaction.StageFileAsync(oldName, replacementPath: null, request.CancellationToken);

            var files = transaction.GetChanges();
            if (!files.HasChanges) { files.Release(); return true; }
            var committed = await CommitFileBackedProjectEditAsync(new(changes, Files: files), request.CancellationToken);
            if (committed) await RefreshHistorySamplesAsync();
            return committed;
        }
    }

    private IEnumerable<ProjectHistoryChange> SampleReferenceChanges(Func<string, string> rewrite)
    {
        foreach (var track in tracks)
        {
            if (track.SelectedSampleFileName is { } selected && rewrite(selected) is { } next && next != selected)
                yield return ValueChange(() => track.SelectedSampleFileName, value => track.SelectedSampleFileName = value, selected, next);

            foreach (var sample in track.Samples)
            {
                var before = sample.FileName;
                var after = rewrite(before);
                if (before != after)
                    yield return ValueChange(() => sample.FileName, value => sample.FileName = value, before, after);
            }

            if (track is not InstrumentalTrack instrument) continue;
            foreach (var (key, value) in instrument.KeyFiles)
            {
                var after = rewrite(value);
                if (value != after)
                    yield return ValueChange(() => instrument.KeyFiles.GetValueOrDefault(key),
                        nextValue => instrument.KeyFiles[key] = nextValue!, value, after);
            }
        }

        if (Project is { } project)
        {
            var before = OHsHitNormalConfiguration.FromProject(project);
            var after = before.Rewrite(rewrite);
            if (before != after)
                yield return ValueChange(() => OHsHitNormalConfiguration.FromProject(project),
                    value => value.ApplyTo(project), before, after);
        }
    }

    private ProjectSampleTransaction? CreateSampleTransaction() =>
        projectPath is { } path && projectFiles is not null && sampleFiles is SampleFileService
            ? new(path) : null;

    private async Task FinishStagedImportAsync(ProjectSampleTransaction transaction)
    {
        var files = transaction.GetChanges();
        if (!files.HasChanges) { files.Release(); return; }
        if (await CommitFileBackedProjectEditAsync(new([], Files: files), CancellationToken.None))
            await RefreshHistorySamplesAsync();
    }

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
