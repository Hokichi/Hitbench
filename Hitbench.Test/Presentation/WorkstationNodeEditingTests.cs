using Hitbench.Core.Entities;
using Hitbench.Services;
using Hitbench.Services.ProjectFiles;
using Hitbench.ViewModels.Shell;

namespace Hitbench.Test.Presentation;

public class WorkstationNodeEditingTests
{
    [Test]
    public void SelectionModePreventsCreationButKeepsEditing()
    {
        Assert.That(vm.IsAdditionMode, Is.True);
        vm.IsAdditionMode = false;
        Assert.That(vm.PlaceSample(first, 1500), Is.False);
        Assert.That(vm.PlaceSample(first, a.Timestamp), Is.True);
        Assert.That(vm.BeginNodeDrag(first, a), Is.True);
        vm.CancelNodeDrag();
        Assert.That(vm.CanPlaceSamples, Is.True);
        vm.IsAdditionMode = true;
        Assert.That(vm.PlaceSample(first, 1500), Is.True);
    }

    [Test]
    public void SelectingNodesDisablesFollowingEvenForUnchangedSelection()
    {
        vm.ScrollWithMarker = true; vm.SelectNode(first, a, false);
        Assert.That(vm.ScrollWithMarker, Is.False);
        vm.ScrollWithMarker = true; vm.SelectNode(first, a, false);
        Assert.That(vm.ScrollWithMarker, Is.False);
        vm.ScrollWithMarker = true; vm.SelectNode(second, c, true);
        Assert.That(vm.ScrollWithMarker, Is.False);
    }

    [Test]
    public void InvalidSelectionAndClearingDoNotEnableFollowing()
    {
        vm.ScrollWithMarker = true;
        Assert.That(vm.SelectNode(first, new Sample(), false), Is.False);
        Assert.That(vm.ScrollWithMarker, Is.True);
        vm.SetNodeSelection([a]); vm.ClearNodeSelection();
        Assert.That(vm.ScrollWithMarker, Is.False);
    }

    [Test]
    public void PlacingAndRestoringSelectionDisablesFollowing()
    {
        vm.ScrollWithMarker = true; Assert.That(vm.PlaceSample(first, 1500), Is.True);
        Assert.That(vm.ScrollWithMarker, Is.False);
        var selected = vm.SelectedSamples.ToArray();
        vm.ClearNodeSelection(); vm.ScrollWithMarker = true;
        vm.RestoreNodeSelection(selected, vm.LoadGeneration);
        Assert.That(vm.SelectedSamples, Has.Count.EqualTo(1));
        Assert.That(vm.ScrollWithMarker, Is.False);
    }

    private WorkstationPageVM vm = null!;
    private StubWorkstationAudioService audio = null!;
    private DelayedProjectFileService saves = null!;
    private Track first = null!, second = null!;
    private Sample a = null!, b = null!, c = null!;

    [SetUp]
    public async Task Setup()
    {
        a = new Sample { Timestamp = 1000, FileName = "a.wav" };
        b = new Sample { Timestamp = 1250, FileName = "a.wav" };
        c = new Sample { Timestamp = 1125, FileName = "b.wav" };
        first = new Track { SelectedSampleFileName = "a.wav", Samples = [a, b] };
        second = new Track { SelectedSampleFileName = "b.wav", Samples = [c] };
        var project = new ProjectData { UninheritedPoints = TimingTestData.Points([0], [120]), Tracks = [first, second] };
        var source = new StubWorkstationSourceService { Load = (_, _) => Task.FromResult(new WorkstationSource("map.osu", "audio.wav", project)) };
        audio = new StubWorkstationAudioService();
        saves = new DelayedProjectFileService(); saves.Release();
        vm = new WorkstationPageVM(source, new MarkerPlaybackCoordinator(audio, Task.Delay), new ImmediateUiScheduler(),
            new StubSampleFileService(["a.wav", "b.wav"]), projectFiles: saves,
            trackRemovalDialog: new StubTrackRemovalDialogService { Confirm = _ => Task.FromResult(true) });
        await vm.LoadAsync("project.json", CancellationToken.None);
        vm.AcknowledgePresentationReady(vm.LoadGeneration);
        vm.IsAdditionMode = true; // This fixture exercises Add-mode editing; startup Select is covered separately.
        vm.SelectedTrack = first;
        await vm.FlushPlaybackUpdatesAsync(); await vm.FlushSavesAsync();
    }

    [Test]
    public async Task SweepTracksMembershipAcrossAnchor()
    {
        var start = TimeSpan.FromMilliseconds(1000);
        var anchor = TimeSpan.FromMilliseconds(1125);
        var position = vm.Position;
        Assert.That(vm.BeginWaveformSweep(anchor), Is.False);
        vm.IsAdditionMode = false;
        Assert.That(vm.BeginWaveformSweep(anchor), Is.True);
        vm.UpdateWaveformSweep(TimeSpan.FromMilliseconds(1250));
        Assert.That(vm.SelectedSamples, Is.EquivalentTo(new[] { c, b }));
        vm.UpdateWaveformSweep(TimeSpan.FromMilliseconds(1150));
        Assert.That(vm.SelectedSamples, Is.EqualTo(new[] { c }));
        vm.UpdateWaveformSweep(start);
        Assert.That(vm.SelectedSamples, Is.EquivalentTo(new[] { a, c }));
        vm.UpdateWaveformSweep(TimeSpan.FromMilliseconds(990));
        Assert.That(vm.WaveformSelection?.Start, Is.EqualTo(TimeSpan.FromMilliseconds(990)));
        vm.FinishWaveformSweep();
        Assert.That(vm.WaveformSelection, Is.Null);
        Assert.That(vm.SelectedSamples, Is.EquivalentTo(new[] { a, c }));
        Assert.That(vm.Position, Is.EqualTo(position));
        vm.BeginWaveformSweep(TimeSpan.Zero);
        vm.UpdateWaveformSweep(TimeSpan.FromMilliseconds(999));
        Assert.That(vm.SelectedSamples, Is.Empty);
        vm.ClearNodeSelection();
        vm.CancelWaveformSweep();
        Assert.That(vm.SelectedSamples, Is.Empty);
        second.SelectedSampleFileName = "missing.wav";
        vm.BeginWaveformSweep(start);
        vm.UpdateWaveformSweep(anchor);
        Assert.That(vm.SelectedSamples, Is.EqualTo(new[] { a }));
        vm.SetNodeSelection([b]);
        vm.CancelWaveformSweep();
        Assert.That(vm.SelectedSamples, Is.EqualTo(new[] { b }));
        vm.IsAdditionMode = true;
        Assert.That(vm.SelectedSamples, Is.Empty);
        vm.IsAdditionMode = false;
        vm.SetNodeSelection([b]);
        vm.BeginWaveformSweep(start);
        vm.UpdateWaveformSweep(anchor);
        await vm.LoadAsync("project.json", default);
        vm.CancelWaveformSweep();
        Assert.That(vm.WaveformSelection, Is.Null);
        Assert.That(vm.BeginWaveformSweep(start), Is.False);
        Assert.That(vm.SelectedSamples, Is.Empty);
    }
    [TearDown]
    public async Task Cleanup() { await vm.DeactivateAsync(); audio.Dispose(); }

    [Test]
    public void OccupiedPlacementSelectsInsteadOfStacking()
    {
        var revision = vm.SamplesRevision;
        Assert.That(vm.PlaceSample(first, 1000), Is.True);
        Assert.That(first.Samples.Count, Is.EqualTo(2));
        Assert.That(vm.SelectedSamples.Single(), Is.SameAs(a));
        Assert.That(vm.SamplesRevision, Is.EqualTo(revision));
    }

    [Test]
    public void SelectionUsesLiveIdentityAndToggle()
    {
        Assert.That(vm.SelectNode(first, a, false), Is.True);
        Assert.That(vm.SelectNode(second, c, true), Is.True);
        Assert.That(vm.SelectedSamples, Is.EquivalentTo(new[] { a, c }));
        vm.SelectNode(first, a, true);
        Assert.That(vm.SelectedSamples.Single(), Is.SameAs(c));
        Assert.That(vm.SelectNode(first, new Sample { Timestamp = 1000 }, false), Is.False);
        vm.SetNodeSelection([a, a, c, new Sample()]);
        Assert.That(vm.SelectedSamples, Is.EquivalentTo(new[] { a, c }));
    }

    [Test]
    public async Task PastePreservesTimingOnSelectedTrack()
    {
        vm.SetNodeSelection([a, b, c]);
        Assert.That(vm.CopySelectedNodes(), Is.True);
        a.Timestamp = 2000; a.FileName = "b.wav";
        first.Samples.Remove(b);
        await vm.SeekCommand.ExecuteAsync(TimeSpan.FromMilliseconds(3010));
        Assert.That(await vm.PasteCopiedNodesAsync(), Is.True);
        Assert.That(vm.SelectedSamples.Select(n => n.Timestamp).Order(), Is.EqualTo(new[] { 3000, 3125, 3250 }));
        var earliest = vm.SelectedSamples.Single(n => n.Timestamp == 3000);
        Assert.That(earliest.FileName, Is.EqualTo("a.wav"));
        Assert.That(first.Samples.Contains(earliest), Is.True);
        Assert.That(second.Samples.Last().Timestamp, Is.EqualTo(3125));
        var copies = vm.SelectedSamples.ToArray();
        Assert.That(await vm.PasteCopiedNodesAsync(), Is.False);
        Assert.That(vm.SelectedSamples, Is.EquivalentTo(copies));
        await vm.UndoCommand.ExecuteAsync(null);
        Assert.That(first.Samples.Count, Is.EqualTo(1));
        Assert.That(second.Samples.Count, Is.EqualTo(1));
        await vm.RedoCommand.ExecuteAsync(null);
        Assert.That((first.Samples.Count, second.Samples.Count), Is.EqualTo((3, 2)));
    }

    [Test]
    public async Task PastePublishesOneSaveAndPlaybackRefresh()
    {
        vm.SetNodeSelection([a, c]); vm.CopySelectedNodes();
        await vm.SeekCommand.ExecuteAsync(TimeSpan.FromMilliseconds(3000));
        await vm.FlushSavesAsync(); await vm.FlushPlaybackUpdatesAsync();
        var writes = saves.Writes; var scheduled = audio.SampleUpdates.Count; var revision = vm.SamplesRevision;
        Assert.That(await vm.PasteCopiedNodesAsync(), Is.True);
        await vm.FlushSavesAsync(); await vm.FlushPlaybackUpdatesAsync();
        Assert.That(vm.SamplesRevision, Is.EqualTo(revision + 1));
        Assert.That(saves.Writes, Is.EqualTo(writes + 1));
        Assert.That(audio.SampleUpdates.Count, Is.EqualTo(scheduled + 1));
        var saved = ProjectDataSerializer.Deserialize(saves.LatestJson!);
        Assert.That((saved.Tracks[0].Samples.Last().Timestamp, saved.Tracks[1].Samples.Last().Timestamp),
            Is.EqualTo((3000, 3125)));
    }

    [TestCase(260, 1250, 1500, 1375)]
    [TestCase(-260, 750, 1000, 875)]
    [TestCase(-10000, 0, 250, 125)]
    [TestCase(10000, 9625, 9875, 9750)]
    public async Task DragIsDraftUntilReleaseAndCommitsOneGroup(double delta, int x, int y, int z)
    {
        vm.SetNodeSelection([a, b, c]);
        var writes = saves.Writes; var scheduled = audio.SampleUpdates.Count; var revision = vm.SamplesRevision;
        Assert.That(vm.BeginNodeDrag(first, a), Is.True);
        vm.PreviewNodeDrag(delta);
        Assert.That(new[] { a.Timestamp, b.Timestamp, c.Timestamp }, Is.EqualTo(new[] { 1000, 1250, 1125 }));
        Assert.That(vm.NodePreviewTimestamps[a], Is.EqualTo(x));
        Assert.That(saves.Writes, Is.EqualTo(writes));
        Assert.That(audio.SampleUpdates.Count, Is.EqualTo(scheduled));
        Assert.That(await vm.CommitNodeDragAsync(), Is.True);
        Assert.That(new[] { a.Timestamp, b.Timestamp, c.Timestamp }, Is.EqualTo(new[] { x, y, z }));
        Assert.That(vm.SamplesRevision, Is.EqualTo(revision + 1));
        await vm.FlushSavesAsync(); await vm.FlushPlaybackUpdatesAsync();
        Assert.That(saves.Writes, Is.EqualTo(writes + 1));
        Assert.That(audio.SampleUpdates.Count, Is.EqualTo(scheduled + 1));
        Assert.That(ProjectDataSerializer.Deserialize(saves.LatestJson!).Tracks[0].Samples[0].Timestamp, Is.EqualTo(x));
        vm.UndoCommand.Execute(null);
        Assert.That(new[] { a.Timestamp, b.Timestamp, c.Timestamp }, Is.EqualTo(new[] { 1000, 1250, 1125 }));
        vm.RedoCommand.Execute(null);
        Assert.That(a.Timestamp, Is.EqualTo(x));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task CancelOrZeroMovementLeavesHistoryAndRedoAlone(bool zero)
    {
        vm.PlaceSample(first, 500); vm.UndoCommand.Execute(null);
        vm.SetNodeSelection([a, c]); vm.BeginNodeDrag(first, a); vm.PreviewNodeDrag(zero ? 0 : 260);
        if (zero) Assert.That(await vm.CommitNodeDragAsync(), Is.False);
        else vm.CancelNodeDrag();
        Assert.That(a.Timestamp, Is.EqualTo(1000));
        Assert.That(vm.CanRedo, Is.True);
        Assert.That(vm.NodePreviewTimestamps, Is.Empty);
    }

    [Test]
    public async Task StaleDragCannotCommitPartialMovement()
    {
        vm.SetNodeSelection([a, c]); vm.BeginNodeDrag(first, a); vm.PreviewNodeDrag(250);
        c.Timestamp = 999;
        Assert.That(await vm.CommitNodeDragAsync(), Is.False);
        Assert.That(a.Timestamp, Is.EqualTo(1000));
        Assert.That(c.Timestamp, Is.EqualTo(999));
        Assert.That(vm.CanUndo, Is.False);
    }

    [Test]
    public void GroupDeletionRestoresIdentityAndIndexInOneStep()
    {
        vm.SetNodeSelection([a, b, c]);
        Assert.That(vm.RemoveSelectedNodes(), Is.True);
        Assert.That(first.Samples, Is.Empty); Assert.That(second.Samples, Is.Empty);
        Assert.That(vm.SelectedSamples, Is.Empty);
        vm.UndoCommand.Execute(null);
        Assert.That(first.Samples, Is.EqualTo(new[] { a, b }));
        Assert.That(second.Samples.Single(), Is.SameAs(c));
        vm.RedoCommand.Execute(null);
        Assert.That(first.Samples, Is.Empty);
    }

    [Test]
    public async Task ReloadAndDeactivationClearTransientEditing()
    {
        vm.SetNodeSelection([a, c]); vm.CopySelectedNodes(); vm.BeginNodeDrag(first, a); vm.PreviewNodeDrag(250);
        var oldGeneration = vm.LoadGeneration;
        await vm.LoadAsync("project.json", CancellationToken.None);
        vm.AcknowledgePresentationReady(vm.LoadGeneration);
        vm.RestoreNodeSelection([a, c], oldGeneration);
        Assert.That(vm.SelectedSamples, Is.Empty);
        Assert.That(vm.CanPasteNodes, Is.False);
        Assert.That(vm.IsNodeDragActive, Is.False);
        vm.SetNodeSelection([a]); vm.CopySelectedNodes();
        await vm.DeactivateAsync();
        Assert.That(vm.SelectedSamples, Is.Empty);
        Assert.That(vm.CanPasteNodes, Is.False);
        Assert.That(vm.CopySelectedNodes(), Is.False);
        Assert.That(await vm.PasteCopiedNodesAsync(), Is.False);
    }

    [Test]
    public async Task KeyboardMovesEarliestNodeWithoutDistortingFormation()
    {
        vm.SetNodeSelection([a, b, c]);
        Assert.That(await vm.MoveSelectedNodesAsync(true), Is.True);
        Assert.That(new[] { a.Timestamp, b.Timestamp, c.Timestamp }, Is.EqualTo(new[] { 1125, 1375, 1250 }));
        Assert.That(await vm.MoveSelectedNodesAsync(false), Is.True);
        Assert.That(a.Timestamp, Is.EqualTo(1000));
        vm.Project!.UninheritedPoints = TimingTestData.Replace(vm.Project!.UninheritedPoints, [123], false); a.Timestamp = 122; b.Timestamp = 366;
        vm.SetNodeSelection([a, b]);
        Assert.That(await vm.MoveSelectedNodesAsync(false), Is.True);
        Assert.That(new[] { a.Timestamp, b.Timestamp }, Is.EqualTo(new[] { 0, 244 }));
    }

    [Test]
    public async Task BusyReturnBlocksEditsAndCancelsDraft()
    {
        vm.SetNodeSelection([a, c]); vm.CopySelectedNodes(); vm.BeginNodeDrag(first, a); vm.PreviewNodeDrag(250);
        vm.IsReturning = true;
        Assert.That(vm.IsNodeDragActive, Is.False);
        Assert.That(vm.CanCopyNodes, Is.False);
        Assert.That(await vm.PasteCopiedNodesAsync(), Is.False);
        Assert.That(vm.RemoveSelectedNodes(), Is.False);
        Assert.That(a.Timestamp, Is.EqualTo(1000));
        vm.IsReturning = false;
    }
}
