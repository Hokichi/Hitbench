using Hitbench.Core.Entities;
using Hitbench.Services.FileSystem;

namespace Hitbench.ViewModels.Shell;

public partial class WorkstationPageVM
{
    private readonly Dictionary<InstrumentalTrack, (string Name, long Revision, bool ShowPreview)> folderNamesPending = new(ReferenceEqualityComparer.Instance);
    private long folderRequestRevision;
    private Task folderWork = Task.CompletedTask;
    private bool folderRenamesActive;
    private bool flushFolderRenames;
    private CancellationTokenSource? folderDelay;

    private void QueueInstrumentFolderRename(InstrumentalTrack track, string name, bool showPreview = false)
    {
        folderNamesPending[track] = (name, ++folderRequestRevision, showPreview);
        folderDelay?.Cancel();
        if (!folderRenamesActive) { folderRenamesActive = true; folderWork = RenameInstrumentFoldersAsync(); }
        NotifyInstrumentState();
        if (showPreview) NotifyTrackPresentation();
    }

    private async Task RenameInstrumentFoldersAsync()
    {
        await Task.Yield();
        while (folderNamesPending.Count > 0)
        {
            folderDelay?.Dispose(); folderDelay = new();
            if (!flushFolderRenames)
            {
                try { await (folderRenameDelay ?? Task.Delay)(TimeSpan.FromMilliseconds(250), folderDelay.Token); }
                catch (OperationCanceledException) when (folderDelay.IsCancellationRequested) { if (!flushFolderRenames) continue; }
            }
            while (instrumentBusy || managingSamples || importBusy || removalBusy) await Task.Delay(25);
            foreach (var (track, request) in folderNamesPending.ToArray())
            {
                if (!folderNamesPending.TryGetValue(track, out var current) || current.Revision != request.Revision)
                    continue;
                if (track.Name != request.Name)
                    await RenameInstrumentFolderAsync(track, request.Name);
                if (folderNamesPending.TryGetValue(track, out current) && current.Revision == request.Revision)
                {
                    folderNamesPending.Remove(track);
                    if (request.ShowPreview) NotifyTrackPresentation();
                }
            }
        }
        folderDelay?.Dispose(); folderDelay = null;
        folderRenamesActive = false;
        NotifyInstrumentState();
    }

    private async Task<bool> RenameInstrumentFolderAsync(InstrumentalTrack track, string name, Hitbench.Resources.DataModels.OHsTrackAppearanceResult? appearance = null, Func<bool>? cancelled = null)
    {
        if (!tracks.Contains(track) || Project is null || projectPath is null) return false;
        var applied = false;
        var project = Project; var path = projectPath; var generation = loadGeneration;
        try
        {
            var old = track.FolderName;
            var reserved = tracks.OfType<InstrumentalTrack>().Where(t => t != track).Select(t => t.FolderName).Append(Services.OHsDefaultSamples.FolderName).ToArray();
            using var transaction = CreateSampleTransaction();
            if (transaction is not null)
            {
                var destination = SampleFileService.AllocateFolder(path, name, old, reserved);
                if (old != destination)
                    await transaction.StageMoveAsync(old, destination, directory: true, CancellationToken.None);
                if (cancelled?.Invoke() == true || !IsCurrentProject(path, project, generation)) return false;
                string RewritePath(string file) => file.StartsWith(old + "/", StringComparison.OrdinalIgnoreCase)
                    ? destination + file[old.Length..] : file;
                var changes = SampleReferenceChanges(RewritePath).Append(ValueChange(
                    () => (track.Name, track.FolderName, track.Color),
                    value => (track.Name, track.FolderName, track.Color) = value,
                    (track.Name, old, track.Color), (name, destination, appearance is null ? track.Color : appearance.Color))).ToArray();
                var appliedTransaction = await CommitFileBackedProjectEditAsync(new(changes, Files: transaction.GetChanges()), CancellationToken.None);
                if (appliedTransaction) await RefreshHistorySamplesAsync();
                return appliedTransaction;
            }
            var renamed = await sampleFiles!.RenameFolderAsync(path, old, name, reserved, CancellationToken.None);
            await uiScheduler.InvokeAsync(() =>
            {
                if (cancelled?.Invoke() == true || deactivated || generation != loadGeneration || !ReferenceEquals(project, Project) || !tracks.Contains(track)) return;
                string Rewrite(string file) => file.StartsWith(old + "/", StringComparison.OrdinalIgnoreCase) ? renamed + file[old.Length..] : file;
                foreach (var item in tracks)
                {
                    if (item is InstrumentalTrack instrument)
                        foreach (var key in instrument.KeyFiles.Keys.ToArray()) instrument.KeyFiles[key] = Rewrite(instrument.KeyFiles[key]);
                    if (item.SelectedSampleFileName is { } selected) item.SelectedSampleFileName = Rewrite(selected);
                    foreach (var sample in item.Samples) sample.FileName = Rewrite(sample.FileName);
                }
                Hitbench.Resources.DataModels.OHsHitNormalConfiguration.FromProject(project).Rewrite(Rewrite).ApplyTo(project);
                history.RewriteSampleNames(Rewrite);
                track.Name = name; track.FolderName = renamed;
                if (appearance is not null) track.Color = appearance.Color;
                applied = true;
                NotifyTrackPresentation();
                RefreshAvailableSamples(availableSamples.Select(Rewrite).ToArray(), false);
                samplesRevision++; OnPropertyChanged(nameof(SamplesRevision));
                instrumentRevision++; PublishInstrumentSnapshot(); QueueSave(); QueuePlaybackUpdate();
            }, CancellationToken.None);
        }
        catch (Exception error) { await uiScheduler.InvokeAsync(() =>
        { if (!deactivated && generation == loadGeneration && ReferenceEquals(project, Project)) ErrorMessage = "Could not rename instrumental folder: " + error.Message; }, CancellationToken.None); }
        return applied;
    }

    public async Task SettleInstrumentalFoldersAsync()
    {
        flushFolderRenames = true;
        folderDelay?.Cancel();
        try { await folderWork; }
        finally { flushFolderRenames = false; }
    }
}
