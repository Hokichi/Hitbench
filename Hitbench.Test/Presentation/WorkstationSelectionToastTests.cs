using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Hitbench.Core.Entities;
using Hitbench.Resources.CustomControls;
using Hitbench.Views.Pages;

namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA), NonParallelizable]
public class WorkstationSelectionToastTests
{
    [Test]
    public void SelectionSummaryTracksMembershipAndBothClearActions()
    {
        new VolumeWheelTests().SetUp();
        var samples = new[] { 100, 200, 300 }.Select(time => new Sample { Timestamp = time, FileName = "a.wav" }).ToArray();
        var project = new ProjectData
        {
            UninheritedPoints = TimingTestData.Points([0], [120]),
            Tracks = [new Track { SelectedSampleFileName = "a.wav", Samples = [.. samples] }]
        };
        var vm = WorkstationSkinDefaultsTests.Create(project, new());
        var page = new WorkstationPage(vm);
        page.SetProjectPath("project.json");
        using var view = new InMemoryView(new Window { Content = page, Width = 1100, Height = 800 });
        try
        {
            UiTestPump.Run(page.LoadCompletion);
            view.UpdateLayout();
            var focus = Keyboard.FocusedElement;
            vm.SetNodeSelection(samples.Take(2));
            view.UpdateLayout();
            Assert.That(vm.HasMultipleSelectedNodes, Is.True);
            var button = Actions(page).Single(action => AutomationProperties.GetName(action) == "Deselect All");
            Assert.That(button.Style, Is.SameAs(button.FindResource("OHsBalloonNeutralActionStyle")));
            Assert.That(button.IsTabStop, Is.False);
            Assert.That(button.Command, Is.SameAs(vm.ClearNodeSelectionCommand));
            var summary = (TextBlock)page.FindName("SelectionSummary");
            Assert.That(AutomationProperties.GetLiveSetting(summary), Is.EqualTo(AutomationLiveSetting.Polite));
            Assert.That(summary.Text, Is.EqualTo("2 nodes selected"));
            Assert.That(button.IsVisible, Is.True);
            vm.SetNodeSelection(samples);
            view.UpdateLayout();
            Assert.That(summary.Text, Is.EqualTo("3 nodes selected"));
            Assert.That(Keyboard.FocusedElement, Is.SameAs(focus));
            vm.SetNodeSelection(samples.Take(2));
            vm.SetNodeSelection(samples.Take(1));
            view.UpdateLayout();
            Assert.That(vm.HasMultipleSelectedNodes, Is.False);
            Assert.That(button.IsVisible, Is.False);
            vm.IsAdditionMode = false;
            vm.BeginWaveformSweep(TimeSpan.Zero);
            vm.UpdateWaveformSweep(TimeSpan.FromMilliseconds(220));
            view.UpdateLayout();
            Assert.That(summary.Text, Is.EqualTo("2 nodes selected"));
            vm.UpdateWaveformSweep(TimeSpan.FromMilliseconds(320));
            view.UpdateLayout();
            Assert.That(summary.Text, Is.EqualTo("3 nodes selected"));
            vm.UpdateWaveformSweep(TimeSpan.FromMilliseconds(110));
            view.UpdateLayout();
            Assert.That(button.IsVisible, Is.False);
            vm.UpdateWaveformSweep(TimeSpan.FromMilliseconds(320));
            vm.FinishWaveformSweep();
            view.UpdateLayout();
            button.InvokeAction();
            Assert.That(vm.SelectedSamples, Is.Empty);
            Assert.That(vm.WaveformSelection, Is.Null);
            vm.SetNodeSelection(samples);
            page.Timeline.CaptureScrubPointer = () => true;
            page.Timeline.ReleaseScrubPointer = () => { };
            Assert.That(page.Timeline.BeginWaveformSelection(0), Is.True);
            page.Timeline.UpdateWaveformSelection(25);
            Assert.That(page.HandlePlaybackKey(Key.Escape, ModifierKeys.None, false, page), Is.True);
            Assert.That(vm.SelectedSamples, Has.Count.EqualTo(3));
            Assert.That(page.HandlePlaybackKey(Key.Escape, ModifierKeys.None, false, page), Is.True);
            Assert.That(vm.SelectedSamples, Is.Empty);
            Assert.That(vm.WaveformSelection, Is.Null);
            Assert.That(vm.HasMultipleSelectedNodes, Is.False);
        }
        finally { UiTestPump.Run(page.DeactivateAsync()); }
    }

    private static IEnumerable<BalloonButton> Actions(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is BalloonButton action) yield return action;
            else foreach (var nested in Actions(child)) yield return nested;
        }
    }
}
