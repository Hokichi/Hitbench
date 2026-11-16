using Hitbench.Services;
using Hitbench.Services.FileSystem;

namespace Hitbench.ViewModels.Popups;

public sealed partial class InstrumentalArrangementDrawerVM
{
    private readonly ISamplePreviewService? preview;
    private readonly PlaybackVolumeSettings? playbackVolumes;
    private readonly CancellationTokenSource previewLifetime = new();
    private CancellationTokenSource? previewCancellation;
    private Task previewCompletion = Task.CompletedTask;
    private string? auditionKey;
    private Task? previewStop;
    public Task PreviewCompletion => previewCompletion;

    public Task PreviewKeyAsync(string key, CancellationToken token)
    {
        if (closed || preview is null || !KeyFiles.TryGetValue(key, out var path) ||
            snapshot.AvailableFiles is { } available && !available.Contains(path, StringComparer.OrdinalIgnoreCase)) return Task.CompletedTask;
        previewCancellation?.Cancel();
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token, previewLifetime.Token);
        previewCancellation = cancellation;
        previewCompletion = PlayPreviewAsync(previewCompletion, path, cancellation);
        return previewCompletion;
    }

    private async Task PlayPreviewAsync(Task previous, string path, CancellationTokenSource cancellation)
    {
        try
        {
            await previous;
            cancellation.Token.ThrowIfCancellationRequested();
            await preview!.StopAsync(CancellationToken.None);
            cancellation.Token.ThrowIfCancellationRequested();
            await preview.PlayAsync(SamplePaths.Resolve(snapshot.Context.ProjectPath, path), playbackVolumes?.ApplicationVolume ?? 100, cancellation.Token);
            if (cancellation.IsCancellationRequested) await preview.StopAsync(CancellationToken.None);
            else
            {
                var state = await preview.GetSnapshotAsync(cancellation.Token);
                if (state.Error is not null) await scheduler.InvokeAsync(() => { if (!closed && !cancellation.IsCancellationRequested) ErrorMessage = state.Error; }, cancellation.Token);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error) { await scheduler.InvokeAsync(() => { if (!closed) ErrorMessage = error.Message; }, CancellationToken.None); }
        finally
        {
            if (ReferenceEquals(previewCancellation, cancellation)) previewCancellation = null;
            cancellation.Dispose();
        }
    }

    private Task StopPreviewAsync() => previewStop ??= StopPreviewCoreAsync();
    private async Task StopPreviewCoreAsync()
    {
        previewLifetime.Cancel();
        try
        {
            await previewCompletion;
            if (preview is not null)
            {
                try { await preview.StopAsync(CancellationToken.None); }
                finally { await preview.DisposeAsync(); }
            }
        }
        finally { previewLifetime.Dispose(); }
    }
}
