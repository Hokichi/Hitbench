using Hitbench.Core.Entities;
using Hitbench.Resources.CustomControls;
using Hitbench.Services;
using Hitbench.ViewModels.Shell;
using Hitbench.Views.Pages;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA)]
[NonParallelizable]
public class WorkstationRegionSelectionTests
{
    private WorkstationPage page = null!;
    private WorkstationPageVM vm = null!;
    private InMemoryView view = null!;
    private BeatGridView[] grids = [];
    private Sample first = null!, second = null!;
    private DelayedProjectFileService saves = null!;

    [SetUp]
    public void Setup()
    {
        new VolumeWheelTests().SetUp();
        first = new Sample { Timestamp = 1000, FileName = "a.wav" };
        second = new Sample { Timestamp = 1500, FileName = "b.wav" };
        var data = new ProjectData
        {
            UninheritedPoints = TimingTestData.Points([0], [120]),
            Tracks =
            [new Track { SelectedSampleFileName = "a.wav", Samples = [first] },
             new Track { SelectedSampleFileName = "b.wav", Samples = [second] }]
        };
        saves = new DelayedProjectFileService(); saves.Release();
        vm = new WorkstationPageVM(new StubWorkstationSourceService { Load = (_, _) => Task.FromResult(new WorkstationSource("map.osu", "audio.wav", data)) },
            new MarkerPlaybackCoordinator(new StubWorkstationAudioService(), Task.Delay), new ImmediateUiScheduler(),
            new StubSampleFileService(["a.wav", "b.wav"]), projectFiles: saves);
        page = new WorkstationPage(vm); page.SetProjectPath("project.json");
        view = new InMemoryView(new Window { Content = page, Width = 1100, Height = 800 });
        UiTestPump.Run(page.LoadCompletion); view.UpdateLayout();
        vm.IsAdditionMode = false;
        grids = Descendants<BeatGridView>(page).ToArray();
        foreach (var grid in grids) { grid.ContentWidth = 1000; grid.ViewportWidth = 500; grid.HorizontalOffset = 0; }
    }

    [TearDown]
    public void Cleanup() { UiTestPump.Run(page.DeactivateAsync()); view.Dispose(); }

    private Point PagePoint(int row, double x, double y) => grids[row].TranslatePoint(new Point(x, y), page);

    private void StartBox(bool reverse = false, double left = 40, double right = 250)
    {
        var start = reverse ? PagePoint(1, right, grids[1].ActualHeight - 1) : PagePoint(0, left, 1);
        var end = reverse ? PagePoint(0, left, 1) : PagePoint(1, right, grids[1].ActualHeight - 1);
        var row = reverse ? 1 : 0;
        Assert.That(page.BeginNodePointer(grids[row], page.TranslatePoint(start, grids[row]), start), Is.True);
        page.UpdateNodePointer(end, grids[1 - row], page.TranslatePoint(end, grids[1 - row]));
    }

    private void Release() => UiTestPump.Run(page.CompleteNodePointerAsync());

    [Test]
    public void WaveformSweepProjectsAcrossTrackViewport()
    {
        var owner = Descendants<OHsWorkstationTrackList>(page).Single();
        var list = (ListBox)owner.FindName("TrackList");
        Assert.That(vm.BeginWaveformSweep(TimeSpan.FromMilliseconds(500)), Is.True);
        vm.UpdateWaveformSweep(TimeSpan.FromMilliseconds(800));
        Assert.That(vm.SelectedSamples, Is.Empty);
        Assert.That(owner.IsWaveformSweepVisible, Is.True);
        Assert.That(page.IsRegionSelectionActive, Is.False);
        var overlay = AdornerLayer.GetAdornerLayer(list)!.GetAdorners(list)!.Single();
        Assert.That(overlay, Is.TypeOf<OHsSelectionRegionAdorner>());
        Assert.That(overlay.IsHitTestVisible, Is.False);
        vm.UpdateWaveformSweep(TimeSpan.FromMilliseconds(1600));
        Assert.That(vm.SelectedSamples, Is.EquivalentTo(new[] { first, second }));
        grids[0].DataContext = new Track();
        owner.RefreshViewport();
        Assert.That(owner.IsWaveformSweepVisible, Is.True);
        vm.FinishWaveformSweep();
        Assert.That(owner.IsWaveformSweepVisible, Is.False);
        AssertNoAdorner();
        vm.BeginWaveformSweep(TimeSpan.Zero);
        vm.UpdateWaveformSweep(TimeSpan.FromMilliseconds(900));
        vm.CancelWaveformSweep();
        AssertNoAdorner();
        Assert.That(vm.SelectedSamples, Is.EquivalentTo(new[] { first, second }));
        vm.BeginWaveformSweep(TimeSpan.Zero);
        vm.UpdateWaveformSweep(TimeSpan.FromMilliseconds(900));
        owner.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent, owner));
        AssertNoAdorner();
    }

    [TestCase(1000, 50)]
    [TestCase(2000, 250)]
    public void TrackSweepUsesWaveformTimeScale(double width, double offset)
    {
        var clip = new Rect(130, 10, 500, 120);
        var range = (TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3));
        var duration = TimeSpan.FromSeconds(10);
        var projected = OHsWorkstationTimeline.ProjectRange(range, duration, width, offset);
        Assert.That(OHsWorkstationTrackList.ProjectSweep(clip, range, duration, width, offset),
            Is.EqualTo(new Rect(clip.Left + projected.Left, clip.Top, projected.Width, clip.Height)));
    }
    [Test]
    public void RightClickClearsRectangleWithoutRemovingNodes()
    {
        StartBox();
        Release();
        Assert.That(vm.SelectedSamples, Has.Count.EqualTo(2));
        var press = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Right)
            { RoutedEvent = Mouse.PreviewMouseDownEvent };
        grids[0].RaiseEvent(press);
        Assert.That(press.Handled, Is.True);
        Assert.That(vm.SelectedSamples, Is.Empty);
        Assert.That(vm.Tracks[0].Samples, Does.Contain(first));
    }
    private void AssertNoAdorner()
    {
        var list = (ListBox)((Hitbench.Views.Pages.OHsWorkstationTrackList)page.FindName("TrackListComponent")).FindName("TrackList");
        Assert.That(AdornerLayer.GetAdornerLayer(list)!.GetAdorners(list), Is.Null);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RectangleAcrossTracksSelectsIntersectedNodes(bool reverse)
    {
        StartBox(reverse);
        Assert.That(page.IsRegionSelectionActive, Is.True);
        Assert.That(vm.SelectedSamples, Is.EquivalentTo(new[] { first, second }));
        Assert.That(vm.IsNodeDragActive, Is.False); Assert.That(vm.CanUndo, Is.False);
        var list = (ListBox)((Hitbench.Views.Pages.OHsWorkstationTrackList)page.FindName("TrackListComponent")).FindName("TrackList");
        var adorner = AdornerLayer.GetAdornerLayer(list)!.GetAdorners(list)!.Single();
        Assert.That(adorner, Is.TypeOf<OHsSelectionRegionAdorner>());
        Assert.That(adorner.IsHitTestVisible, Is.False);
        Release(); Assert.That(page.IsRegionSelectionActive, Is.False); AssertNoAdorner();
        Assert.That(vm.SelectedSamples, Is.EquivalentTo(new[] { first, second }));
        Assert.That(vm.Tracks.Sum(t => t.Samples.Count), Is.EqualTo(2));
    }

    [Test]
    public void AdditionModeDragDoesNotStartRectangleOrChangeSelection()
    {
        vm.IsAdditionMode = true; vm.SetNodeSelection([first]);
        StartBox();
        Assert.That(page.IsRegionSelectionActive, Is.False);
        Assert.That(vm.SelectedSamples.Single(), Is.SameAs(first));
        Release(); AssertNoAdorner();
        Assert.That(vm.Tracks.Sum(t => t.Samples.Count), Is.EqualTo(2));
        Assert.That(vm.CanUndo, Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ModeChangeCancelsSelectionGestureWithoutPlacingNodes(bool activeBox)
    {
        if (activeBox) StartBox();
        else
        {
            vm.SetNodeSelection([first, second]);
            var start = PagePoint(0, 300, 1);
            page.BeginNodePointer(grids[0], new Point(300, 1), start);
        }
        vm.IsAdditionMode = true;
        Assert.That(page.IsRegionSelectionActive, Is.False);
        Assert.That(vm.SelectedSamples, Is.Empty);
        Release(); AssertNoAdorner();
        Assert.That(vm.Tracks.Sum(t => t.Samples.Count), Is.EqualTo(2));
        Assert.That(vm.CanUndo, Is.False);
    }

    [Test]
    public void PartialIntersectionSelectsNode()
    {
        StartBox(right: grids[0].GetSampleBounds(first.Timestamp).Left + 1);
        Assert.That(vm.SelectedSamples.Single(), Is.SameAs(first));
    }

    [Test]
    public void RegionClipsToHorizontalViewport()
    {
        var offscreen = new Sample { Timestamp = 9000, FileName = "b.wav" }; vm.Tracks[1].Samples.Add(offscreen);
        StartBox(right: 2000);
        Assert.That(vm.SelectedSamples, Is.EquivalentTo(new[] { first, second }));
    }

    [Test]
    public void RectangleUsesCurrentHorizontalOffsetAndScale()
    {
        foreach (var grid in grids) { grid.ContentWidth = 2000; grid.HorizontalOffset = 180; }
        StartBox(left: 5, right: 160);
        Assert.That(vm.SelectedSamples, Is.EquivalentTo(new[] { first, second }));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void BlankClickPlacesOnlyInAdditionMode(bool addition)
    {
        vm.IsAdditionMode = addition; vm.SetNodeSelection([first]);
        var p = PagePoint(0, 300, grids[0].ActualHeight / 2);
        Assert.That(page.BeginNodePointer(grids[0], new Point(300, grids[0].ActualHeight / 2), p), Is.True);
        Assert.That(vm.Tracks[0].Samples.Count, Is.EqualTo(1));
        Release(); Assert.That(vm.Tracks[0].Samples.Count, Is.EqualTo(addition ? 2 : 1));
        if (addition) Assert.That(vm.Tracks[0].Samples.Last().Timestamp, Is.EqualTo(3000));
        else Assert.That(vm.SelectedSamples, Is.Empty);
    }

    [Test]
    public void EmptyBoxReturningToOriginNeverPlacesNode()
    {
        vm.SetNodeSelection([first]); StartBox(left: 300, right: 400);
        Assert.That(vm.SelectedSamples, Is.Empty);
        var origin = PagePoint(0, 300, 1);
        page.UpdateNodePointer(origin, grids[0], new Point(300, 1));
        Release(); Assert.That(vm.Tracks.Sum(t => t.Samples.Count), Is.EqualTo(2));
        Assert.That(vm.CanUndo, Is.False);
    }

    [TestCase("selected")]
    [TestCase("unselected")]
    [TestCase("blank")]
    public void CtrlDragCopiesNodesAndLeavesBlankSpaceSelectionAlone(string origin)
    {
        vm.SetNodeSelection([second]);
        var row = origin == "selected" ? 1 : 0;
        var x = origin == "blank" ? 300 : origin == "selected" ? 150 : 100;
        var p = PagePoint(row, x, grids[row].ActualHeight / 2);
        Assert.That(page.BeginNodePointer(grids[row], new Point(x, grids[row].ActualHeight / 2), p, ModifierKeys.Control), Is.True);
        page.UpdateNodePointer(new Point(p.X + 100, p.Y + 100), grids[row], new Point(x + 100, grids[row].ActualHeight / 2), ModifierKeys.Control);
        Release();
        if (origin == "blank") Assert.That(vm.SelectedSamples.Single(), Is.SameAs(second));
        else
        {
            var original = row == 0 ? first : second;
            var copy = vm.SelectedSamples.Single();
            Assert.That(copy, Is.Not.SameAs(original));
            Assert.That((copy.Timestamp, copy.FileName), Is.EqualTo((original.Timestamp + 1000, original.FileName)));
            Assert.That(vm.Tracks[row].Samples.Contains(copy), Is.True);
        }
        Assert.That(new[] { first.Timestamp, second.Timestamp }, Is.EqualTo(new[] { 1000, 1500 }));
        Assert.That(vm.CanUndo, Is.EqualTo(origin != "blank")); AssertNoAdorner();
    }

    [Test]
    public void CtrlClickTogglesOnlyAfterRelease()
    {
        vm.SetNodeSelection([second]); var p = PagePoint(0, 100, grids[0].ActualHeight / 2);
        page.BeginNodePointer(grids[0], new Point(100, grids[0].ActualHeight / 2), p, ModifierKeys.Control);
        Assert.That(vm.SelectedSamples.Single(), Is.SameAs(second));
        Release(); Assert.That(vm.SelectedSamples, Is.EquivalentTo(new[] { first, second }));
        page.BeginNodePointer(grids[0], new Point(100, grids[0].ActualHeight / 2), p, ModifierKeys.Control);
        Release(); Assert.That(vm.SelectedSamples.Single(), Is.SameAs(second));
    }

    [Test]
    public void IntroducingCtrlSwitchesMovementToDuplication()
    {
        var p = PagePoint(0, 100, grids[0].ActualHeight / 2);
        page.BeginNodePointer(grids[0], new Point(100, grids[0].ActualHeight / 2), p);
        page.UpdateNodePointer(new Point(p.X + 50, p.Y), grids[0], new Point(150, grids[0].ActualHeight / 2));
        Assert.That(vm.IsNodeDragActive, Is.True);
        page.UpdateNodePointer(new Point(p.X + 100, p.Y), grids[0], new Point(200, grids[0].ActualHeight / 2), ModifierKeys.Control);
        Release(); Assert.That(first.Timestamp, Is.EqualTo(1000)); Assert.That(vm.CanUndo, Is.True);
        var copy = vm.SelectedSamples.Single();
        Assert.That(copy, Is.Not.SameAs(first));
        Assert.That((copy.Timestamp, copy.FileName), Is.EqualTo((2000, "a.wav")));
        Assert.That(vm.Tracks[0].Samples.Contains(copy), Is.True); AssertNoAdorner();
        vm.UndoCommand.Execute(null);
        Assert.That(vm.Tracks[0].Samples.Single(), Is.SameAs(first));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void EscapeKeepsSelectionAndRepeatedKeyDoesNotClear(bool moveNodes)
    {
        if (moveNodes)
        {
            vm.SetNodeSelection([first, second]); var p = PagePoint(0, 100, grids[0].ActualHeight / 2);
            page.BeginNodePointer(grids[0], new Point(100, grids[0].ActualHeight / 2), p);
            page.UpdateNodePointer(new Point(p.X + 50, p.Y), grids[0], new Point(150, grids[0].ActualHeight / 2));
        }
        else StartBox();
        Assert.That(page.HandlePlaybackKey(Key.Escape, ModifierKeys.None, false, grids[0]), Is.True);
        Assert.That(vm.SelectedSamples, Is.EquivalentTo(new[] { first, second }));
        Assert.That(page.IsRegionSelectionActive, Is.False); Assert.That(vm.IsNodeDragActive, Is.False);
        page.HandlePlaybackKey(Key.Escape, ModifierKeys.None, true, grids[0]);
        Assert.That(vm.SelectedSamples, Is.EquivalentTo(new[] { first, second }));
        Release(); Assert.That(first.Timestamp, Is.EqualTo(1000)); AssertNoAdorner();
        page.HandlePlaybackKey(Key.Escape, ModifierKeys.None, false, grids[0]);
        Assert.That(vm.SelectedSamples, Is.Empty);
    }

    [TestCase("capture")]
    [TestCase("recycle")]
    [TestCase("overlay")]
    [TestCase("deactivate")]
    [TestCase("disabled")]
    [TestCase("invalid")]
    public void CancelledBoxDoesNotCommitPlacement(string reason)
    {
        StartBox();
        switch (reason)
        {
            case "capture": page.TrackListComponent.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.LostMouseCaptureEvent }); break;
            case "recycle": grids[0].DataContext = new Track(); break;
            case "unload": grids[0].RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent)); break;
            case "overlay": page.ShowVolumeOverlay(false, new Point(), false, false); break;
            case "deactivate": UiTestPump.Run(page.DeactivateAsync()); break;
            case "disabled": vm.IsReturning = true; break;
            case "invalid": page.UpdateNodePointer(new Point(double.NaN, 0), null, default); break;
        }
        Assert.That(page.IsRegionSelectionActive, Is.False); Release(); AssertNoAdorner();
        Assert.That(vm.Tracks.Sum(t => t.Samples.Count), Is.EqualTo(2)); Assert.That(vm.CanUndo, Is.False);
        if (reason != "deactivate") Assert.That(vm.SelectedSamples, Is.EquivalentTo(new[] { first, second }));
    }

    [Test]
    public void RectangleDoesNotSelectTracksBelowViewportOrForceRealization()
    {
        for (var i = 0; i < 40; i++) vm.Project!.Tracks.Add(new Track { SelectedSampleFileName = "a.wav", Samples = [new Sample { Timestamp = 1000, FileName = "a.wav" }] });
        UiTestPump.Run(vm.LoadAsync("project.json", default)); view.UpdateLayout();
        vm.AcknowledgePresentationReady(vm.LoadGeneration);
        grids = Descendants<BeatGridView>(page).ToArray();
        foreach (var grid in grids) { grid.ContentWidth = 1000; grid.ViewportWidth = 500; }
        var p = PagePoint(0, 40, 1);
        page.BeginNodePointer(grids[0], new Point(40, 1), p);
        page.UpdateNodePointer(new Point(p.X + 210, p.Y + 10000), null, default);
        Assert.That(vm.SelectedSamples.Contains(first), Is.True);
        Assert.That(vm.SelectedSamples.Contains(vm.Tracks.Last().Samples.Single()), Is.False);
        Assert.That(((ListBox)((Hitbench.Views.Pages.OHsWorkstationTrackList)page.FindName("TrackListComponent")).FindName("TrackList")).ItemContainerGenerator.ContainerFromItem(vm.Tracks.Last()), Is.Null);
    }

    [Test]
    public void ScrolledSelectionCanEditAndReturnWithLatestSnapshot()
    {
        StartBox();
        var point = PagePoint(1, 2000, grids[1].ActualHeight - 1);
        page.UpdateNodePointer(point, null, default);
        page.TrackListComponent.AdvanceRegionSelection(TimeSpan.FromMilliseconds(50));
        view.UpdateLayout(); Release();
        Assert.That(vm.SelectedSamples, Is.Not.Empty);
        vm.DeleteSelectedNodesCommand.Execute(null);
        var returning = vm.PrepareToReturnAsync(default); UiTestPump.Run(returning);
        Assert.That(returning.Result, Is.True);
        var saved = Hitbench.Services.ProjectFiles.ProjectDataSerializer.Deserialize(saves.LatestJson!);
        Assert.That(saved.Tracks.SelectMany(track => track.Samples), Is.Empty);
        Assert.That(page.TrackListComponent.IsRegionAutoScrollActive, Is.False);
        Assert.That(vm.HasPendingSaves, Is.False);
    }

    [Test]
    public void VerticalAutoscrollKeepsOriginAfterRowRecycling()
    {
        foreach (var track in vm.Project!.Tracks) foreach (var sample in track.Samples) sample.Timestamp = 100;
        for (var i = 0; i < 100; i++) vm.Project.Tracks.Add(new Track { SelectedSampleFileName = "a.wav", Samples = [new Sample { Timestamp = 100, FileName = "a.wav" }] });
        UiTestPump.Run(vm.LoadAsync("project.json", default)); view.UpdateLayout(); vm.AcknowledgePresentationReady(vm.LoadGeneration);
        var component = page.TrackListComponent;
        var list = (ListBox)component.FindName("TrackList");
        foreach (var grid in Descendants<BeatGridView>(page))
        {
            grid.SetBinding(BeatGridView.ContentWidthProperty, new System.Windows.Data.Binding(nameof(component.TimelineContentWidth)) { Source = component, Mode = System.Windows.Data.BindingMode.OneWay });
            grid.SetBinding(BeatGridView.ViewportWidthProperty, new System.Windows.Data.Binding(nameof(component.TrackViewportWidth)) { Source = component, Mode = System.Windows.Data.BindingMode.OneWay });
            grid.SetBinding(BeatGridView.HorizontalOffsetProperty, new System.Windows.Data.Binding(nameof(component.TimelineHorizontalOffset)) { Source = component, Mode = System.Windows.Data.BindingMode.OneWay });
        }
        view.UpdateLayout();
        var source = Descendants<BeatGridView>(page).First();
        var begin = source.TranslatePoint(new Point(1, 1), page);
        Assert.That(page.BeginNodePointer(source, new Point(1, 1), begin), Is.True);
        var end = source.TranslatePoint(new Point(source.ViewportWidth - 1, component.ActualHeight + 100), page);
        page.UpdateNodePointer(end, null, default);
        for (var i = 0; i < 100; i++) { component.AdvanceRegionSelection(TimeSpan.FromMilliseconds(50)); view.UpdateLayout(); }
        Assert.That(page.IsRegionSelectionActive, Is.True);
        Assert.That(list.ItemContainerGenerator.ContainerFromIndex(0), Is.Null);
        Assert.That(vm.SelectedSamples, Does.Contain(first));
        Assert.That(vm.SelectedSamples.Count, Is.GreaterThan(2));
        Assert.That(list.ItemContainerGenerator.ContainerFromIndex(101), Is.Null);
        Release(); Assert.That(component.IsRegionAutoScrollActive, Is.False);
    }

    [Test]
    public void OutsideRegionPointerScrollsHorizontally()
    {
        StartBox();
        var component = page.TrackListComponent;
        var before = component.TimelineHorizontalOffset;
        page.UpdateNodePointer(new Point(page.ActualWidth + 100, 300), null, default);
        component.AdvanceRegionSelection(TimeSpan.FromMilliseconds(50));
        view.UpdateLayout();
        Assert.That(component.TimelineHorizontalOffset, Is.GreaterThan(before));
        Assert.That(page.IsRegionSelectionActive, Is.True);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found) yield return found;
            foreach (var foundChild in Descendants<T>(child)) yield return foundChild;
        }
    }
}
