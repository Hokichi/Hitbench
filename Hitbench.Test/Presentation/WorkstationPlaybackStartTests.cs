using CommunityToolkit.Mvvm.Messaging;
using Hitbench.Core.Entities;
using Hitbench.Resources.Messages;
using Hitbench.Services;
using Hitbench.ViewModels.Shell;

namespace Hitbench.Test.Presentation;

public sealed class WorkstationPlaybackStartTests
{
    private static async Task<WorkstationPageVM> Load(StubWorkstationAudioService audio, WeakReferenceMessenger messenger, ImmediateUiScheduler? scheduler = null)
    {
        var source = new StubWorkstationSourceService
        {
            Load = (_, _) => Task.FromResult(new WorkstationSource("map", "audio", new ProjectData
            {
                UninheritedPoints = TimingTestData.Points([0], [120]),
                Tracks = [new Track { SelectedSampleFileName = "hit.wav", Samples = [new Sample { Timestamp = 0, FileName = "hit.wav" }] }]
            }))
        };
        var vm = new WorkstationPageVM(source, new MarkerPlaybackCoordinator(audio, (_, token) => Task.Delay(Timeout.Infinite, token)), scheduler ?? new ImmediateUiScheduler(), messenger: messenger);
        await vm.LoadAsync("project.json", default); vm.AcknowledgePresentationReady(vm.LoadGeneration);
        return vm;
    }

    [Test]
    public async Task NotificationPrecedesAudioAndUsesResetPositionOnRestart()
    {
        var audio = new StubWorkstationAudioService(); var messenger = new WeakReferenceMessenger();
        var vm = await Load(audio, messenger); var order = new List<string>();
        var recipient = new object(); OHsWorkstationPlaybackStartingMessage? received = null;
        messenger.Register<OHsWorkstationPlaybackStartingMessage>(recipient, (_, message) => { received = message; order.Add("align"); });
        audio.Playing = () => order.Add("play");
        try
        {
            await vm.SeekCommand.ExecuteAsync(TimeSpan.FromSeconds(3)); await vm.PlayPauseCommand.ExecuteAsync(null);
            Assert.That(order, Is.EqualTo(new[] { "align", "play" }));
            Assert.That(received, Is.EqualTo(new OHsWorkstationPlaybackStartingMessage(vm.PlaybackContextId, vm.LoadGeneration, TimeSpan.FromSeconds(3))));
            await vm.PlayPauseCommand.ExecuteAsync(null);
            Assert.That(order.Count, Is.EqualTo(2), "pausing must not realign");
            audio.Snapshot = audio.Snapshot with { Position = TimeSpan.FromSeconds(10), IsPlaying = false };
            order.Clear(); await vm.PlayPauseCommand.ExecuteAsync(null);
            Assert.That(order, Is.EqualTo(new[] { "align", "play" })); Assert.That(received!.Position, Is.EqualTo(TimeSpan.Zero));
        }
        finally { await vm.DeactivateAsync(); GC.KeepAlive(recipient); }
    }

    [TestCase("stop")]
    [TestCase("seek")]
    [TestCase("deactivate")]
    [TestCase("reload")]
    public async Task CancelledPreparationCannotNotifyOrStart(string action)
    {
        var audio = new StubWorkstationAudioService(); var messenger = new WeakReferenceMessenger(); var vm = await Load(audio, messenger);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); var recipient = new object(); var starts = 0;
        messenger.Register<OHsWorkstationPlaybackStartingMessage>(recipient, (_, _) => starts++);
        audio.PrepareSamplesAsync = _ => release.Task;
        vm.SetTrackVolume(vm.Tracks[0], 50); var play = vm.PlayPauseCommand.ExecuteAsync(null);
        try
        {
            var cancel = action switch
            {
                "stop" => vm.StopCommand.ExecuteAsync(null),
                "seek" => vm.SeekCommand.ExecuteAsync(TimeSpan.FromSeconds(2)),
                "reload" => vm.LoadAsync("replacement.json", default),
                _ => vm.DeactivateAsync()
            };
            release.TrySetResult(); await cancel; await play;
            Assert.That(audio.PlayCalls, Is.Zero); Assert.That(starts, Is.Zero);
        }
        finally { release.TrySetResult(); await play; await vm.DeactivateAsync(); GC.KeepAlive(recipient); }
    }

    [Test]
    public async Task CancellationDuringPresentationYieldCannotStartAudio()
    {
        var audio = new StubWorkstationAudioService(); var messenger = new WeakReferenceMessenger(); var scheduler = new ImmediateUiScheduler();
        var vm = await Load(audio, messenger, scheduler); var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        scheduler.Yield = token => release.Task.WaitAsync(token);
        try
        {
            var play = vm.PlayPauseCommand.ExecuteAsync(null); await vm.StopCommand.ExecuteAsync(null);
            release.TrySetResult(); await play;
            Assert.That(audio.PlayCalls, Is.Zero);
        }
        finally { release.TrySetResult(); await vm.DeactivateAsync(); }
    }

    [Test]
    public async Task RecipientFailurePreventsAudioAndUsesCommandErrorBoundary()
    {
        var audio = new StubWorkstationAudioService(); var messenger = new WeakReferenceMessenger(); var vm = await Load(audio, messenger);
        var recipient = new object();
        messenger.Register<OHsWorkstationPlaybackStartingMessage>(recipient, (_, _) => throw new InvalidOperationException("alignment failed"));
        try
        {
            await vm.PlayPauseCommand.ExecuteAsync(null);
            Assert.That(audio.PlayCalls, Is.Zero); Assert.That(vm.ErrorMessage, Is.EqualTo("alignment failed"));
        }
        finally { await vm.DeactivateAsync(); GC.KeepAlive(recipient); }
    }
}