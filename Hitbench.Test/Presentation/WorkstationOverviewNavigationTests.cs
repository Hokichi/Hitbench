using System.Windows;
using Hitbench.Services;
using Hitbench.ViewModels.Shell;
using Hitbench.Views.Pages;

namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA), NonParallelizable]
public sealed class WorkstationOverviewNavigationTests
{
    [SetUp]
    public void Setup() => new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();

    [TestCase(false, false)] [TestCase(false, true)] [TestCase(true, false)] [TestCase(true, true)]
    public void OverviewPansWithoutSeekingOrChangingFollow(bool isStatic, bool follow)
    {
        var audio = new StubWorkstationAudioService();
        var vm = new WorkstationPageVM(new StubWorkstationSourceService(), new MarkerPlaybackCoordinator(audio, Task.Delay), new ImmediateUiScheduler());
        var timeline = new OHsWorkstationTimeline { DataContext = vm };
        using var view = new InMemoryView(new Window { Content = timeline, Width = 600, Height = 180 });
        try
        {
            UiTestPump.Run(vm.LoadAsync("project.json", default)); vm.AcknowledgePresentationReady(vm.LoadGeneration);
            vm.SetMarkerMode(isStatic); vm.ScrollWithMarker = follow;
            view.UpdateLayout(); timeline.ApplyMarkerMode(); view.UpdateLayout();
            var target = timeline.MinimumHorizontalOffset + .6 * (timeline.ScrollableWidth - timeline.MinimumHorizontalOffset);
            timeline.PanOverviewTo(target); view.UpdateLayout(); timeline.FollowPlaybackPosition(); view.UpdateLayout();
            Assert.Multiple(() =>
            {
                Assert.That(timeline.TimelineHorizontalOffset, Is.EqualTo(target).Within(.01));
                Assert.That(audio.SeekCalls, Is.Zero);
                Assert.That(vm.Position, Is.EqualTo(TimeSpan.Zero));
                Assert.That(vm.IsPlaying, Is.False);
                Assert.That(vm.ScrollWithMarker, Is.EqualTo(follow));
            });
            timeline.PanOverviewTo(double.NaN); view.UpdateLayout();
            Assert.That(timeline.TimelineHorizontalOffset, Is.EqualTo(target).Within(.01));
            timeline.PanOverviewTo(double.MaxValue); view.UpdateLayout();
            Assert.That(timeline.TimelineHorizontalOffset, Is.EqualTo(timeline.ScrollableWidth).Within(.01));
        }
        finally { UiTestPump.Run(vm.DeactivateAsync()); }
    }

    [TestCase(false)] [TestCase(true)]
    public void DragTurnsOffFollowAndRetainsManualViewportInMovingMarkerMode(bool isStatic)
    {
        var audio = new StubWorkstationAudioService();
        var vm = new WorkstationPageVM(new StubWorkstationSourceService(), new MarkerPlaybackCoordinator(audio, Task.Delay), new ImmediateUiScheduler());
        var timeline = new OHsWorkstationTimeline { DataContext = vm };
        using var view = new InMemoryView(new Window { Content = timeline, Width = 600, Height = 180 });
        try
        {
            UiTestPump.Run(vm.LoadAsync("project.json", default)); vm.AcknowledgePresentationReady(vm.LoadGeneration);
            vm.SetMarkerMode(isStatic); vm.ScrollWithMarker = true;
            view.UpdateLayout(); timeline.ApplyMarkerMode(); view.UpdateLayout();
            UiTestPump.Run(vm.PlayPauseCommand.ExecuteAsync(null));
            timeline.BeginOverviewNavigation();
            Assert.That(vm.ScrollWithMarker, Is.False);
            var target = timeline.ScrollableWidth * .6;
            timeline.PanOverviewTo(target); view.UpdateLayout(); timeline.FollowPlaybackPosition(); view.UpdateLayout();
            Assert.That(timeline.TimelineHorizontalOffset, Is.EqualTo(target).Within(.01));
            timeline.EndOverviewNavigation(); view.UpdateLayout();
            if (isStatic) Assert.That(timeline.TimelineHorizontalOffset, Is.LessThan(target));
            else Assert.That(timeline.TimelineHorizontalOffset, Is.EqualTo(target).Within(.01));
            Assert.That(audio.SeekCalls, Is.Zero);
            Assert.That(vm.ScrollWithMarker, Is.False);
        }
        finally { UiTestPump.Run(vm.DeactivateAsync()); }
    }

    [Test]
    public void PausedStaticInspectionSurvivesZoomUntilPositionChanges()
    {
        var vm = new WorkstationPageVM(new StubWorkstationSourceService(), new MarkerPlaybackCoordinator(new StubWorkstationAudioService(), Task.Delay), new ImmediateUiScheduler());
        var timeline = new OHsWorkstationTimeline { DataContext = vm };
        using var view = new InMemoryView(new Window { Content = timeline, Width = 600, Height = 180 });
        try
        {
            UiTestPump.Run(vm.LoadAsync("project.json", default)); vm.AcknowledgePresentationReady(vm.LoadGeneration);
            vm.SetMarkerMode(true); view.UpdateLayout(); timeline.ApplyMarkerMode(); view.UpdateLayout();
            timeline.PanOverviewTo(.6 * timeline.TimelineContentWidth - timeline.TimelineViewportWidth / 2); view.UpdateLayout();
            timeline.CaptureZoomAnchor(); vm.ZoomInCommand.Execute(null); view.UpdateLayout(); timeline.ApplyPendingZoomAnchor();
            timeline.FollowPlaybackPosition(); view.UpdateLayout();
            Assert.That((timeline.TimelineHorizontalOffset + timeline.TimelineViewportWidth / 2) / timeline.TimelineContentWidth, Is.EqualTo(.6).Within(.0001));
            UiTestPump.Run(vm.SeekCommand.ExecuteAsync(TimeSpan.FromSeconds(2))); timeline.FollowPlaybackPosition(); view.UpdateLayout();
            Assert.That(timeline.TimelineHorizontalOffset, Is.EqualTo(.2 * timeline.TimelineContentWidth - timeline.TimelineViewportWidth / 2).Within(.01));
            timeline.PanOverviewTo(.7 * timeline.TimelineContentWidth); timeline.PreparePlaybackStart(TimeSpan.FromSeconds(3)); view.UpdateLayout();
            Assert.That(timeline.TimelineHorizontalOffset, Is.EqualTo(.3 * timeline.TimelineContentWidth - timeline.TimelineViewportWidth / 2).Within(.01));
            timeline.Reset();
        }
        finally { UiTestPump.Run(vm.DeactivateAsync()); }
    }
}
