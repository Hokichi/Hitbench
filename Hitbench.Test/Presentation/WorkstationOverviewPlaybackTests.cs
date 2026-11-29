using CommunityToolkit.Mvvm.Messaging;
using Hitbench.Resources.Messages;
using Hitbench.Services;
using Hitbench.ViewModels.Shell;
using Hitbench.Views.Pages;
using System.Windows;

namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA), NonParallelizable]
public sealed class WorkstationOverviewPlaybackTests
{
    [SetUp]
    public void Setup() => new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();

    [TestCase(false, true, 3)]
    [TestCase(false, true, 10)]
    [TestCase(false, false, 3)]
    [TestCase(true, true, 3)]
    public void ViewportIsAlreadyAlignedWhenAudioStarts(bool isStatic, bool follow, double seconds)
    {
        var messenger = new WeakReferenceMessenger(); var audio = new StubWorkstationAudioService();
        var vm = new WorkstationPageVM(new StubWorkstationSourceService(), new MarkerPlaybackCoordinator(audio, (_, token) => Task.Delay(Timeout.Infinite, token)), new Hitbench.Services.Ui.UiScheduler(System.Windows.Threading.Dispatcher.CurrentDispatcher), messenger: messenger);
        var page = new WorkstationPage(vm, messenger);
        using var view = new InMemoryView(new Window { Content = page, Width = 1000, Height = 700 });
        try
        {
            UiTestPump.Run(vm.LoadAsync("project.json", default)); vm.AcknowledgePresentationReady(vm.LoadGeneration);
            vm.SetMarkerMode(isStatic); vm.ScrollWithMarker = follow; view.UpdateLayout(); view.UpdateLayout();
            UiTestPump.Run(vm.SeekCommand.ExecuteAsync(TimeSpan.FromSeconds(seconds)));
            page.Timeline.PanOverviewTo(.7 * page.TimelineContentWidth); view.UpdateLayout();
            var inspected = page.Timeline.TimelineHorizontalOffset;
            var position = seconds == 10 ? 0 : seconds;
            var expected = isStatic ? position / 10 * page.TimelineContentWidth - page.TimelineViewportWidth / 2 :
                follow ? Math.Clamp(position / 10 * page.TimelineContentWidth, page.Timeline.MinimumHorizontalOffset, page.Timeline.ScrollableWidth) : inspected;
            var calls = 0;
            audio.Playing = () => { calls++; Assert.That(page.Timeline.TimelineHorizontalOffset, Is.EqualTo(expected).Within(.01)); };
            UiTestPump.Run(vm.PlayPauseCommand.ExecuteAsync(null));
            Assert.That(calls, Is.EqualTo(1)); Assert.That(vm.IsPlaying, Is.True);
            UiTestPump.Run(vm.PlayPauseCommand.ExecuteAsync(null));
            UiTestPump.Run(vm.PlayPauseCommand.ExecuteAsync(null));
            Assert.That(calls, Is.EqualTo(2));
        }
        finally { UiTestPump.Run(page.DeactivateAsync()); }
    }

    [Test]
    public void RecipientRejectsOtherContextsAndStaleGenerationsAndUnregisters()
    {
        var messenger = new WeakReferenceMessenger();
        var vm = new WorkstationPageVM(new StubWorkstationSourceService(), new MarkerPlaybackCoordinator(new StubWorkstationAudioService(), Task.Delay), new ImmediateUiScheduler(), messenger: messenger);
        var page = new WorkstationPage(vm, messenger);
        using var view = new InMemoryView(new Window { Content = page, Width = 1000, Height = 700 });
        try
        {
            UiTestPump.Run(vm.LoadAsync("project.json", default)); vm.AcknowledgePresentationReady(vm.LoadGeneration); vm.ScrollWithMarker = true;
            view.UpdateLayout(); page.Timeline.PanOverviewTo(.6 * page.TimelineContentWidth); view.UpdateLayout();
            var inspected = page.Timeline.TimelineHorizontalOffset;
            messenger.Send(new OHsWorkstationPlaybackStartingMessage(Guid.NewGuid(), vm.LoadGeneration, TimeSpan.Zero));
            messenger.Send(new OHsWorkstationPlaybackStartingMessage(vm.PlaybackContextId, vm.LoadGeneration - 1, TimeSpan.Zero));
            Assert.That(page.Timeline.TimelineHorizontalOffset, Is.EqualTo(inspected));
            UiTestPump.Run(page.DeactivateAsync());
            Assert.That(messenger.IsRegistered<OHsWorkstationPlaybackStartingMessage>(page), Is.False);
        }
        finally { UiTestPump.Run(page.DeactivateAsync()); }
    }
}