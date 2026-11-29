using Hitbench.Core.Entities;
using Hitbench.ViewModels.Shell;
using Hitbench.Views.Pages;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA), NonParallelizable]
public sealed class OHsWorkstationTrackRowTests
{
    [Test]
    public void RecycledIdentityCannotEditPreviousTrack()
    {
        new VolumeWheelTests().SetUp();
        var first = new Track { Name = "First", SelectedSampleFileName = "a.wav" };
        var second = new Track { Name = "Second", SelectedSampleFileName = "b.wav" };
        var load = WorkstationSampleConfigurationTests.CreateAsync(first, second);
        UiTestPump.Run(load);
        var vm = load.GetAwaiter().GetResult();
        var row = new OHsWorkstationTrackRow { Track = first, ViewModel = vm, PresentSampleConfiguration = (_, _) => { } };
        using var view = new InMemoryView(new Window { Content = row, Width = 900, Height = 300 });
        try
        {
            Assert.That(row.OpenSampleConfiguration(), Is.True);
            row.Track = second;
            Assert.That(row.IsSampleConfigurationOpen, Is.False);
            row.ConfiguredTrackName = "Stale";
            Assert.That(first.Name, Is.EqualTo("First"));
            Assert.That(second.Name, Is.EqualTo("Second"));
        }
        finally { UiTestPump.Run(vm.DeactivateAsync()); }
    }

    [Test]
    public void TrackIdentityFollowsReorderedAndRecycledContainers()
    {
        new VolumeWheelTests().SetUp();
        var vm = (WorkstationPageVM)WorkstationTestPage.Create().DataContext;
        foreach (var index in Enumerable.Range(0, 9)) vm.Tracks.Add(new Track { Name = $"Track {index}" });
        var list = new OHsWorkstationTrackList { DataContext = vm };
        using var view = new InMemoryView(new Window { Content = list, Width = 900, Height = 180 });
        var items = (ListBox)list.FindName("TrackList");
        var last = vm.Tracks[8];
        try
        {
            items.ScrollIntoView(last); view.UpdateLayout();
            Assert.That(Rows(items).Single(row => ReferenceEquals(row.Track, last)).TrackColorIndex, Is.EqualTo(8));
            vm.Tracks.Move(8, 1); items.ScrollIntoView(last); view.UpdateLayout();
            Assert.That(Rows(items).Single(row => ReferenceEquals(row.Track, last)).TrackColorIndex, Is.EqualTo(1));
            items.ScrollIntoView(vm.Tracks[^1]); view.UpdateLayout();
            foreach (var row in Rows(items))
                Assert.That(row.TrackColorIndex, Is.EqualTo(vm.Tracks.IndexOf(row.Track!)));
        }
        finally { list.Deactivate(); UiTestPump.Run(vm.DeactivateAsync()); }

        static IEnumerable<OHsWorkstationTrackRow> Rows(DependencyObject element)
        {
            if (element is OHsWorkstationTrackRow row) { yield return row; yield break; }
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
                foreach (var child in Rows(VisualTreeHelper.GetChild(element, i))) yield return child;
        }
    }

    [Test]
    public void TrackContextGesturesOpenConfigForCurrentRow()
    {
        new VolumeWheelTests().SetUp();
        var vm = (WorkstationPageVM)WorkstationTestPage.Create().DataContext;
        UiTestPump.Run(vm.LoadAsync("project.json", default));
        vm.AcknowledgePresentationReady(vm.LoadGeneration);
        vm.AddPianoTrackCommand.Execute(null);
        vm.AddPianoTrackCommand.Execute(null);
        var requests = new List<Track?>();
        var row = new OHsWorkstationTrackRow { Track = vm.Tracks[0], ViewModel = vm };
        row.PresentSampleConfiguration = (open, _) => { if (open) requests.Add(row.Track); };
        using var view = new InMemoryView(new Window { Content = row, Width = 900, Height = 300 });
        using var source = new InMemoryPresentationSource();
        try
        {
            var press = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Right) { RoutedEvent = UIElement.PreviewMouseRightButtonDownEvent };
            row.RaiseEvent(press);
            Assert.That(press.Handled, Is.True, "Track menu press must not reach a destructive child right-click handler.");
            var pointer = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Right) { RoutedEvent = UIElement.PreviewMouseRightButtonUpEvent };
            row.RaiseEvent(pointer);
            Assert.That(pointer.Handled, Is.True);
            Assert.That(requests.Last(), Is.SameAs(vm.Tracks[0]));
            row.Track = vm.Tracks[1]; view.UpdateLayout();
            Assert.That(row.IsSampleConfigurationOpen, Is.False);
            row.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Apps) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Assert.That(requests.Count, Is.EqualTo(2));
            Assert.That(requests.Last(), Is.SameAs(vm.Tracks[1]));
            row.CloseSampleConfiguration();
            Assert.That(row.TryOpenTrackConfigurationFromKey(Key.F10, ModifierKeys.None, row), Is.False);
            Assert.That(row.TryOpenTrackConfigurationFromKey(Key.F10, ModifierKeys.Shift, row), Is.True);
            Assert.That(requests.Count, Is.EqualTo(3));
        }
        finally { UiTestPump.Run(vm.DeactivateAsync()); }
    }

    [Test]
    public void AppearanceControlsApplyLiveToCurrentTrack()
    {
        new VolumeWheelTests().SetUp();
        var track = new InstrumentalTrack { Name = "Original" };
        var load = WorkstationSampleConfigurationTests.CreateAsync(track);
        UiTestPump.Run(load);
        var vm = load.GetAwaiter().GetResult();
        var row = new OHsWorkstationTrackRow { Track = track, ViewModel = vm, PresentSampleConfiguration = (_, _) => { } };
        using var view = new InMemoryView(new Window { Content = row, Width = 900, Height = 300 });
        try
        {
            Assert.That(row.OpenSampleConfiguration(), Is.True);
            Assert.That(track.Color, Is.Null);
            var picker = (Hitbench.Resources.CustomControls.OHsColorPicker)row.FindName("TrackConfigurationColorPicker");
            picker.SetCurrentValue(Hitbench.Resources.CustomControls.OHsColorPicker.SelectedColorProperty, "#123456");
            var name = (TextBox)row.FindName("TrackConfigurationNameInput");
            name.SetCurrentValue(TextBox.TextProperty, "Lead");
            Assert.That((track.Name, track.Color), Is.EqualTo(("Lead", "#123456")));
        }
        finally { UiTestPump.Run(vm.DeactivateAsync()); }
    }

    [Test]
    public void TimelineRightButtonPhasesBypassTrackMenu()
    {
        new VolumeWheelTests().SetUp();
        var vm = (WorkstationPageVM)WorkstationTestPage.Create().DataContext;
        var requests = 0;
        var row = new OHsWorkstationTrackRow { Track = new Track(), ViewModel = vm, PresentSampleConfiguration = (_, _) => requests++ };
        using var view = new InMemoryView(new Window { Content = row, Width = 900, Height = 300 });
        try
        {
            foreach (var mode in new[] { false, true })
            {
                vm.IsAdditionMode = mode;
                foreach (var routedEvent in new[] { UIElement.PreviewMouseRightButtonDownEvent, UIElement.PreviewMouseRightButtonUpEvent })
                {
                    var input = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Right) { RoutedEvent = routedEvent };
                    row.SampleTimeline!.RaiseEvent(input);
                    Assert.That(input.Handled, Is.False);
                    Assert.That(requests, Is.Zero);
                }
            }
        }
        finally { UiTestPump.Run(vm.DeactivateAsync()); }
    }

    private static TextBlock? FindNameText(DependencyObject root)
    {
        if (root is TextBlock { Name: "SampleTrackName" } input) return input;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (FindNameText(VisualTreeHelper.GetChild(root, i)) is { } match) return match;
        return null;
    }

    [Test]
    public void NameEditorUsesDraftAndDisplaysAcceptedCommit()
    {
        new VolumeWheelTests().SetUp();
        var vm = (WorkstationPageVM)WorkstationTestPage.Create().DataContext;
        UiTestPump.Run(vm.LoadAsync("project.json", default)); vm.AcknowledgePresentationReady(vm.LoadGeneration);
        vm.AddPianoTrackCommand.Execute(null); var track = vm.Tracks.Single(); track.Name = "Original";
        var row = new OHsWorkstationTrackRow { Track = track, ViewModel = vm };
        using var view = new InMemoryView(new Window { Content = row, Width = 900, Height = 300 });
        vm.BeginTrackRenameCommand.Execute(track); view.UpdateLayout();
        row.TrackNameDraft = "Accepted";
        Assert.That(vm.TrackNameDraft, Is.EqualTo("Accepted")); Assert.That(track.Name, Is.EqualTo("Original"));
        UiTestPump.Run(vm.CommitTrackRenameAsync(track)); view.UpdateLayout();
        Assert.That(track.Name, Is.EqualTo("Accepted"));
        Assert.That(row.TrackNameDraft, Is.EqualTo("Accepted"));
        vm.BeginTrackRenameCommand.Execute(track); row.TrackNameDraft = "Cancelled"; vm.CancelTrackRename(track);
        Assert.That(row.TrackNameDraft, Is.EqualTo("Accepted"));
        UiTestPump.Run(vm.DeactivateAsync());
    }

    [Test]
    public void PopupActionsFollowTrackAndCommandState()
    {
        new VolumeWheelTests().SetUp();
        var vm = (WorkstationPageVM)WorkstationTestPage.Create().DataContext;
        UiTestPump.Run(vm.LoadAsync("project.json", default)); vm.AcknowledgePresentationReady(vm.LoadGeneration);
        vm.AddPianoTrackCommand.Execute(null); vm.AddPianoTrackCommand.Execute(null);
        var a = vm.Tracks[0]; var b = vm.Tracks[1];
        var row = new OHsWorkstationTrackRow { Track = a, ViewModel = vm, PresentSampleConfiguration = (_, _) => { } };
        using var view = new InMemoryView(new Window { Content = row, Width = 900, Height = 300 });
        try
        {
            var up = (Hitbench.Resources.CustomControls.BalloonButton)row.FindName("TrackMoveUpAction");
            var down = (Hitbench.Resources.CustomControls.BalloonButton)row.FindName("TrackMoveDownAction");
            Assert.That(up.CommandParameter, Is.SameAs(a));
            Assert.That(up.Command, Is.SameAs(vm.MoveTrackUpCommand));
            Assert.That(up.IsEnabled, Is.False);
            Assert.That(down.IsEnabled, Is.True);
            row.Track = b; view.UpdateLayout();
            Assert.That(up.CommandParameter, Is.SameAs(b));
            Assert.That(up.IsEnabled, Is.True);
            Assert.That(down.IsEnabled, Is.False);
        }
        finally { UiTestPump.Run(vm.DeactivateAsync()); }
    }

    [Test]
    public void TrackStateAndNameInputFollowCurrentOwner()
    {
        new VolumeWheelTests().SetUp();
        var vm = (WorkstationPageVM)WorkstationTestPage.Create().DataContext;
        UiTestPump.Run(vm.LoadAsync("project.json", default)); vm.AcknowledgePresentationReady(vm.LoadGeneration);
        vm.AddPianoTrackCommand.Execute(null);
        var track = vm.Tracks.Last();
        var row = new OHsWorkstationTrackRow { Track = track, ViewModel = vm };
        using var view = new InMemoryView(new Window { Content = row, Width = 900, Height = 300 });
        vm.SetTrackCollapsed(track, true); row.RefreshPresentation();
        Assert.That(row.IsTrackCollapsed, Is.True);
        vm.BeginTrackRenameCommand.Execute(track); row.RefreshPresentation();
        Assert.That(row.IsRenaming, Is.True);
        row.Track = new Track { Name = "Other" }; view.UpdateLayout();
        Assert.That(row.IsRenaming, Is.False);
        Assert.That(vm.RenamingTrack, Is.Null);
        UiTestPump.Run(vm.DeactivateAsync());
    }

    [Test]
    public void RebindingKeepsLiveTrackAndRestoresSampleChoice()
    {
        new VolumeWheelTests().SetUp();
        var vm = (WorkstationPageVM)WorkstationTestPage.Create().DataContext;
        vm.SampleFiles.Add("a.wav"); vm.SampleFiles.Add("b.wav");
        var a = new Track { Name = "A", SelectedSampleFileName = "a.wav" };
        var b = new Track { Name = "B", SelectedSampleFileName = "b.wav" };
        var row = new OHsWorkstationTrackRow { Track = a, ViewModel = vm };
        using var view = new InMemoryView(new Window { Content = row, Width = 900, Height = 300 });
        row.Track = b; view.UpdateLayout(); row.RefreshPresentation();
        Assert.That(row.Track, Is.SameAs(b));
        var selector = (ComboBox)row.FindName("TrackSampleFileSelector");
        Assert.That(((Hitbench.Resources.DataModels.OHsTrackSampleChoice)selector.SelectedItem).FileName, Is.EqualTo("b.wav"));
        Assert.That(row.SampleTimeline!.DataContext, Is.SameAs(b));
        Assert.That(a.Name, Is.EqualTo("A"));
        row.Track = a; view.UpdateLayout(); row.RefreshPresentation();
        Assert.That(row.SampleTimeline!.DataContext, Is.SameAs(a));
        Assert.That(((Hitbench.Resources.DataModels.OHsTrackSampleChoice)selector.SelectedItem).FileName, Is.EqualTo("a.wav"));
        UiTestPump.Run(vm.DeactivateAsync());
    }
}