using Hitbench.Core.Entities;
using Hitbench.Services;
using Hitbench.ViewModels.Shell;

namespace Hitbench.Test.Presentation;

public sealed class WorkstationTrackReorderTests
{
    [Test]
    public async Task ReorderRetainsNodesSelectionAndHistoryAndRejectsStaleIdentity()
    {
        var a = new Track { SelectedSampleFileName = "hit.wav", Name = "A", Color = "#123456" };
        var b = new InstrumentalTrack { Name = "B", IsCollapsed = true, Notes = [new InstrumentalNote { Key = "C3", Timestamp = 125 }] };
        var saves = new DelayedProjectFileService(); saves.Release();
        var vm = new WorkstationPageVM(new StubWorkstationSourceService { Load = (_, _) => Task.FromResult(new WorkstationSource("map", "song", new ProjectData { Tracks = [a, b], UninheritedPoints = TimingTestData.Points([0], [120]) })) }, new MarkerPlaybackCoordinator(new StubWorkstationAudioService(), Task.Delay), new ImmediateUiScheduler(), projectFiles: saves);
        try
        {
            await vm.LoadAsync("project.json", default); vm.AcknowledgePresentationReady(vm.LoadGeneration); vm.IsAdditionMode = true;
            vm.SampleFiles.Add("hit.wav");
            Assert.That(vm.PlaceSample(a, 125), Is.True);
            var sample = a.Samples.Single(); var note = b.Notes.Single();
            vm.SelectedTrack = a;
            var consistent = true;
            vm.Tracks.CollectionChanged += (_, _) => consistent &= vm.Project!.Tracks.SequenceEqual(vm.Tracks);
            Assert.That(vm.MoveTrack(a, 1), Is.True);
            Assert.That(a.Color, Is.EqualTo("#123456")); Assert.That(b.Color, Is.Null);
            Assert.That(consistent, Is.True); Assert.That(vm.SelectedTrack, Is.SameAs(a));
            Assert.That(b.Notes.Single(), Is.SameAs(note)); Assert.That(b.IsCollapsed, Is.True);
            Assert.That(vm.SelectedSamples.Single(), Is.SameAs(sample));
            vm.UndoCommand.Execute(null);
            Assert.That(vm.Tracks, Is.EqualTo(new Track[] { a, b }));
            Assert.That(a.Samples.Single(), Is.SameAs(sample));
            vm.UndoCommand.Execute(null);
            Assert.That(a.Samples, Is.Empty);
            vm.RedoCommand.Execute(null);
            vm.RedoCommand.Execute(null);
            Assert.That(a.Samples.Single(), Is.SameAs(sample));
            Assert.That(vm.Tracks, Is.EqualTo(new Track[] { b, a }));
            await vm.FlushSavesAsync(); var writes = saves.Writes;
            Assert.That(vm.MoveTrack(a, 1), Is.False); Assert.That(vm.MoveTrack(a, 2), Is.False);
            Assert.That(vm.MoveTrack(new Track(), 0), Is.False);
            await vm.FlushSavesAsync(); Assert.That(saves.Writes, Is.EqualTo(writes));
            await vm.DeactivateAsync(); Assert.That(vm.MoveTrack(a, 0), Is.False);
        }
        finally { await vm.DeactivateAsync(); }
    }
}