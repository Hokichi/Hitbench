using System.Windows;
using Hitbench.Core.Entities;
using Hitbench.Views.Pages;

namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA), NonParallelizable]
public class WorkstationWaveformSelectionTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void OnlySelectDragCommitsWithoutSeeking(bool staticMarker)
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var sample = new Sample { Timestamp = 100, FileName = "a.wav" };
        var project = new ProjectData
        {
            UninheritedPoints = TimingTestData.Points([0], [120]),
            Tracks = [new Track { SelectedSampleFileName = "a.wav", Samples = [sample] },
                new InstrumentalTrack { SelectedSampleFileName = "a.wav", Samples = [new Sample { Timestamp = 100 }] }]
        };
        var vm = WorkstationSkinDefaultsTests.Create(project, new());
        var timeline = new OHsWorkstationTimeline { DataContext = vm, CaptureScrubPointer = () => false, ReleaseScrubPointer = () => { } };
        try
        {
            UiTestPump.Run(vm.LoadAsync("project.json", default));
            vm.AcknowledgePresentationReady(vm.LoadGeneration);
            vm.SetMarkerMode(staticMarker);
            UiTestPump.Layout(timeline, 600, 200);
            timeline.ApplyMarkerMode();
            UiTestPump.Layout(timeline, 600, 200);
            var x = timeline.TimelineContentWidth * .012 - timeline.TimelineHorizontalOffset;
            var position = vm.Position;
            Assert.That(timeline.BeginWaveformSelection(0), Is.False);
            timeline.CaptureScrubPointer = () => true;
            vm.IsAdditionMode = true;
            Assert.That(timeline.BeginWaveformSelection(0), Is.False);
            vm.IsAdditionMode = false;
            foreach (var (from, to) in new[] { (0d, x), (x, 0d) })
            {
                vm.ClearNodeSelection();
                Assert.That(timeline.BeginWaveformSelection(from), Is.True);
                Assert.That(timeline.BeginScrub(from), Is.False);
                timeline.UpdateWaveformSelection(to);
                Assert.That(vm.SelectedSamples, Is.EqualTo(new[] { sample }));
                Assert.That(vm.WaveformSelection?.Start, Is.EqualTo(TimeSpan.Zero));
                Assert.That(vm.WaveformSelection?.End.TotalMilliseconds, Is.EqualTo(120).Within(.001));
                timeline.CompleteWaveformSelection(to);
                Assert.That(vm.WaveformSelection, Is.Null);
                Assert.That(vm.SelectedSamples, Is.EqualTo(new[] { sample }));
                Assert.That(vm.Position, Is.EqualTo(position));
            }
            vm.IsAdditionMode = true;
            vm.SetNodeSelection([sample]);
            Assert.That(timeline.BeginWaveformSelection(0), Is.True);
            timeline.UpdateWaveformSelection(x);
            timeline.CompleteWaveformSelection(x);
            Assert.That(vm.SelectedSamples, Does.Contain(sample));
            Assert.That(vm.WaveformSelection, Is.Null);
            Assert.That(timeline.BeginWaveformSelection(x), Is.True);
            timeline.CompleteWaveformSelection(x);
            Assert.That(vm.SelectedSamples, Is.Empty);
            vm.IsAdditionMode = false;
            foreach (var delta in new[] { 0, SystemParameters.MinimumHorizontalDragDistance / 2 })
            {
                vm.SetNodeSelection([sample]);
                Assert.That(timeline.BeginWaveformSelection(x), Is.True);
                timeline.CompleteWaveformSelection(x + delta);
                Assert.That(vm.SelectedSamples, Is.Empty);
                Assert.That(vm.Position, Is.EqualTo(position));
                Assert.That(vm.WaveformSelection, Is.Null);
            }
            vm.SetNodeSelection([sample]);
            foreach (Action cancel in new Action[] { () => timeline.CancelWaveformSelection(), timeline.Reset,

                () =>
                {
                    UiTestPump.Run(vm.PrepareToReturnAsync(default));
                    Assert.That(vm.CanPlaceSamples, Is.False);
                    Assert.That(timeline.BeginWaveformSelection(x), Is.False);
                    vm.CancelReturn();
                    Assert.That(vm.CanPlaceSamples, Is.True);
                },
                () => timeline.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0)
                    { RoutedEvent = UIElement.LostMouseCaptureEvent }) })
            {
                Assert.That(timeline.BeginWaveformSelection(x), Is.True);
                timeline.UpdateWaveformSelection(x + 40);
                Assert.That(vm.SelectedSamples, Is.Empty);
                cancel();
                Assert.That(vm.SelectedSamples, Is.EqualTo(new[] { sample }));
                timeline.CompleteWaveformSelection(x + 40);
                Assert.That(vm.SelectedSamples, Does.Contain(sample));
                Assert.That(vm.WaveformSelection, Is.Null);
            }
            Assert.That(timeline.BeginWaveformSelection(0), Is.True);
            timeline.UpdateWaveformSelection(x);
            vm.IsAdditionMode = true;
            vm.IsAdditionMode = false;
            timeline.CompleteWaveformSelection(x);
            Assert.That(vm.SelectedSamples, Is.Empty);
            Assert.That(vm.WaveformSelection, Is.Null);
        }
        finally { timeline.Reset(); UiTestPump.Run(vm.DeactivateAsync()); }
    }

    [Test]
    public void ProjectionUsesCurrentScaleAndOffset()
    {
        var range = (TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3));
        Assert.That(OHsWorkstationTimeline.ProjectRange(range, TimeSpan.FromSeconds(10), 1000, 50), Is.EqualTo((50d, 200d)));
        Assert.That(OHsWorkstationTimeline.ProjectRange(range, TimeSpan.FromSeconds(10), 2000, 250), Is.EqualTo((-50d, 400d)));
    }
}
