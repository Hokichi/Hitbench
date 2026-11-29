using Hitbench.Resources.DataModels;
using Hitbench.Services;
using Hitbench.ViewModels.Popups;

namespace Hitbench.Test.Presentation;

public class OHsHitNormalPreviewTests
{
    private static OHsHitNormalPopupVM Create(StubSamplePreviewService preview) =>
        new(new("a.wav", "", "gone.wav"), [new("a.wav", "a.wav"), new("b.wav", "b.wav")],
            Path.Combine(Path.GetTempPath(), "hitnormal-preview", "project.json"), scheduler: new ImmediateUiScheduler(),
            preview: preview, playbackVolumes: new PlaybackVolumeSettings(applicationVolume: 43));

    [Test]
    public async Task PreviewUsesVolumeAndDoesNotAssignAndReplacesTheCurrentSound()
    {
        var preview = new StubSamplePreviewService();
        var vm = Create(preview);
        try
        {
            var a = vm.CatalogSamples.Single(s => s.Path == "a.wav");
            var b = vm.CatalogSamples.Single(s => s.Path == "b.wav");
            Assert.That(a, Is.SameAs(vm.Slots[0].Sample));
            Assert.That(vm.PlayCommand.CanExecute(vm.Slots[1].Sample), Is.False);
            Assert.That(vm.PlayCommand.CanExecute(vm.Slots[2].Sample), Is.False);
            Assert.That(vm.PlayCommand.CanExecute(new OHsHitNormalSample(a.Path, a.DisplayName, a.Source, a.Group)), Is.False);
            await vm.PlayCommand.ExecuteAsync(a);
            Assert.That(a.IsPlaying, Is.True);
            await vm.PlayCommand.ExecuteAsync(b);
            Assert.That(a.IsPlaying, Is.False);
            Assert.That(b.IsPlaying, Is.True);
            Assert.That(preview.PlayedPaths, Is.EqualTo(new[] {
                Path.Combine(Path.GetTempPath(), "hitnormal-preview", "Samples", "a.wav"),
                Path.Combine(Path.GetTempPath(), "hitnormal-preview", "Samples", "b.wav") }));
            Assert.That(preview.PlayedVolumes, Is.EqualTo(new[] { 43, 43 }));
            Assert.That(preview.StartPosition, Is.EqualTo(TimeSpan.Zero));
            await vm.PlayCommand.ExecuteAsync(b);
            Assert.That(b.IsPlaying || preview.Playing, Is.False);
            Assert.That(vm.CreateResult(), Is.EqualTo(new OHsHitNormalConfiguration("a.wav", "", "gone.wav")));
            Assert.That(vm.SelectedSlot, Is.SameAs(vm.Slots[0]));
        }
        finally { await vm.DeactivateAsync(); }
        Assert.That(vm.PlayCommand.CanExecute(vm.Slots[0].Sample), Is.False);
    }

    [Test]
    public async Task CompletionAndFailureClearOnlyTheOwningPreview()
    {
        var pending = new TaskCompletionSource<SamplePreviewSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var preview = new StubSamplePreviewService();
        preview.Snapshot = _ =>
        {
            if (preview.PlayedPaths.Count == 1) { entered.TrySetResult(); return pending.Task; }
            return Task.FromResult(new SamplePreviewSnapshot(false, null, null, TimeSpan.Zero, TimeSpan.Zero));
        };
        var vm = Create(preview);
        var a = vm.Slots[0].Sample;
        var b = vm.CatalogSamples.Single(s => s.Path == "b.wav");
        try
        {
            await vm.PlayCommand.ExecuteAsync(a);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            b.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(b.IsPlaying) && !b.IsPlaying) completed.TrySetResult();
            };
            await vm.PlayCommand.ExecuteAsync(b);
            pending.SetResult(new SamplePreviewSnapshot(true, null, null, TimeSpan.Zero, TimeSpan.Zero));
            await completed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.That(a.IsPlaying || b.IsPlaying, Is.False);

            preview.Play = _ => Task.FromException(new IOException("Unreadable sample"));
            await vm.PlayCommand.ExecuteAsync(a);
            Assert.That(a.IsPlaying, Is.False);
            Assert.That(vm.PlayCommand.CanExecute(a), Is.True);
        }
        finally
        {
            pending.TrySetResult(new SamplePreviewSnapshot(false, null, null, TimeSpan.Zero, TimeSpan.Zero));
            await vm.DeactivateAsync();
        }
    }

    [Test]
    public async Task CloseJoinsStartupIgnoringCancellationAndDisposesOnce()
    {
        var startup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var preview = new StubSamplePreviewService { IgnorePlayCancellation = true,
            Play = token => { entered.SetResult(token); return startup.Task; } };
        var vm = Create(preview);
        var a = vm.Slots[0].Sample;
        var playing = vm.PlayCommand.ExecuteAsync(a);
        var token = await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var closing = vm.DeactivateAsync();
        try
        {
            Assert.That(token.IsCancellationRequested, Is.True);
            Assert.That(closing.IsCompleted, Is.False);
            Assert.That(a.IsPlaying, Is.False);
        }
        finally
        {
            startup.SetResult();
            await Task.WhenAll(playing, closing);
        }
        await vm.DeactivateAsync();
        Assert.That(preview.Playing, Is.False);
        Assert.That(preview.DisposeCalls, Is.EqualTo(1));
    }
}
