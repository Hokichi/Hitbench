using CommunityToolkit.Mvvm.Input;
using Hitbench.Resources.DataModels;
using Hitbench.Services;
using Hitbench.Services.FileSystem;
using System.Diagnostics;

namespace Hitbench.ViewModels.Popups;

public partial class OHsHitNormalPopupVM
{
    private readonly ISamplePreviewService? preview;
    private readonly PlaybackVolumeSettings? playbackVolumes;
    private OHsHitNormalSample? playingSample;
    private int previewGeneration;
    private Task previewOperation = Task.CompletedTask;
    private readonly List<(Task Completion, CancellationTokenSource Cancellation)> previewMonitors = [];

    private bool CanPlay(OHsHitNormalSample? sample) => preview is not null &&
        !deactivated && !lifetime.IsCancellationRequested && sample is not null && discoveredSamples.Contains(sample);

    [RelayCommand(CanExecute = nameof(CanPlay), AllowConcurrentExecutions = true)]
    private Task PlayAsync(OHsHitNormalSample sample)
    {
        if (!CanPlay(sample)) return Task.CompletedTask;

        var generation = ++previewGeneration;
        var requested = ReferenceEquals(playingSample, sample) ? null : sample;
        SetPlayingSample(requested);
        foreach (var monitor in previewMonitors) monitor.Cancellation.Cancel();
        for (var index = previewMonitors.Count - 1; index >= 0; index--)
        {
            if (!previewMonitors[index].Completion.IsCompletedSuccessfully) continue;
            previewMonitors[index].Cancellation.Dispose();
            previewMonitors.RemoveAt(index);
        }
        previewOperation = ChangePreviewAsync(previewOperation, requested, generation, lifetime.Token);
        return previewOperation;
    }

    private async Task ChangePreviewAsync(Task previous, OHsHitNormalSample? sample, int generation, CancellationToken token)
    {
        try
        {
            await previous;
            if (deactivated || generation != previewGeneration || token.IsCancellationRequested) return;
            await preview!.StopAsync(token);
            if (sample is null || deactivated || generation != previewGeneration || token.IsCancellationRequested) return;

            var path = OHsHitNormalSamples.Resolve(projectPath!, mapsetDirectory ?? "", sample.Path);
            await preview.PlayAsync(path, playbackVolumes?.ApplicationVolume ?? 100, token);
            if (deactivated || generation != previewGeneration || token.IsCancellationRequested) return;
            var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
            previewMonitors.Add((MonitorPreviewAsync(generation, cancellation.Token), cancellation));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            Trace.TraceWarning("Hitnormal preview failed: {0}", error.Message);
            await ClearPreviewAsync(generation);
        }
    }

    private async Task MonitorPreviewAsync(int generation, CancellationToken token)
    {
        try
        {
            while (true)
            {
                await Task.Delay(50, token);
                var state = await preview!.GetSnapshotAsync(token);
                token.ThrowIfCancellationRequested();
                if (state.IsPlaying) continue;
                if (state.Error is { } error) Trace.TraceWarning("Hitnormal preview failed: {0}", error);
                await ClearPreviewAsync(generation);
                return;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            Trace.TraceWarning("Hitnormal preview status failed: {0}", error.Message);
            await ClearPreviewAsync(generation);
        }
    }

    private Task ClearPreviewAsync(int generation) => scheduler!.InvokeAsync(() =>
    {
        if (!deactivated && !lifetime.IsCancellationRequested && generation == previewGeneration)
            SetPlayingSample(null);
    }, CancellationToken.None);

    private void SetPlayingSample(OHsHitNormalSample? sample)
    {
        if (playingSample is not null) playingSample.IsPlaying = false;
        playingSample = sample;
        if (sample is not null) sample.IsPlaying = true;
    }

    private async Task ClosePreviewAsync()
    {
        if (preview is null) return;
        try { await previewOperation; }
        finally
        {
            try { await Task.WhenAll(previewMonitors.Select(monitor => monitor.Completion)); }
            finally
            {
                foreach (var monitor in previewMonitors) monitor.Cancellation.Dispose();
                previewMonitors.Clear();
                try { await preview.StopAsync(CancellationToken.None); }
                finally { await preview.DisposeAsync(); }
            }
        }
    }
}
