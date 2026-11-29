using CommunityToolkit.Mvvm.Messaging;
using Hitbench.Core.Entities;
using Hitbench.Resources.DataModels;
using Hitbench.Resources.Messages;
using Hitbench.Services;
using Hitbench.ViewModels.Popups;
using Hitbench.ViewModels.Shell;

namespace Hitbench.Test.Presentation;

public class InstrumentalNoteHistoryIntegrationTests
{
    [Test]
    public async Task DragCopyUndoAndRedoPreserveIdentities()
    {
        var track = new InstrumentalTrack { KeyFiles = new() { ["C4"] = "piano.wav" } };
        var messenger = new WeakReferenceMessenger();
        var dialog = new StubInstrumentalTrackDialogService();
        var scheduler = new ImmediateUiScheduler();
        var owner = new WorkstationPageVM(new StubWorkstationSourceService
        {
            Load = (_, _) => Task.FromResult(new WorkstationSource("map", "song",
                new ProjectData { Tracks = [track], UninheritedPoints = TimingTestData.Points([0], [120]) }))
        }, new MarkerPlaybackCoordinator(new StubWorkstationAudioService(), Task.Delay), scheduler,
            messenger: messenger, instrumentDialogs: dialog);
        InstrumentalTrackSnapshot? latest = null;
        messenger.Register<InstrumentalTrackChangedMessage>(this, (_, message) => latest = message.Snapshot);
        dialog.Arrangement = async (context, _) =>
        {
            var vm = new InstrumentalArrangementDrawerVM(context, messenger, scheduler);
            try
            {
                await vm.InitializeAsync(default);
                vm.PlaceNote("C4", 1000);
                vm.PlaceNote("E4", 1250);
                var before = latest!;
                var anchor = before.Notes.Single(note => note.Key == "C4");
                var sources = before.Notes.Select(note => note.Id).ToArray();
                vm.DropNotes(sources, anchor.Id, "C4", 2000, true);
                Assert.That(latest!.Revision, Is.EqualTo(before.Revision + 1));
                var copies = latest.Notes.Where(note => !sources.Contains(note.Id)).ToArray();
                Assert.That(copies, Has.Length.EqualTo(2));
                Assert.That(vm.SelectedNoteIds, Is.EquivalentTo(copies.Select(note => note.Id)));

                vm.UndoCommand.Execute(null);
                var undone = latest;
                Assert.That(undone!.Notes, Is.EqualTo(before.Notes));
                vm.DropNotes(sources, anchor.Id, "C4", 1040, true);
                Assert.That(latest!.Revision, Is.EqualTo(undone.Revision));
                Assert.That(vm.ErrorMessage, Is.Null);
                Assert.That(vm.CanRedo, Is.True);
                vm.RedoCommand.Execute(null);
                Assert.That(latest.Notes, Is.SupersetOf(copies));
                Assert.That(latest.Revision, Is.EqualTo(undone.Revision + 1));
            }
            finally { await vm.DeactivateAsync(); }
        };
        try
        {
            await owner.LoadAsync("project.json", default);
            owner.AcknowledgePresentationReady(owner.LoadGeneration);
            await owner.ViewArrangementCommand.ExecuteAsync(track);
        }
        finally
        {
            await owner.DeactivateAsync();
            messenger.UnregisterAll(this);
        }
    }

    [Test]
    public async Task BatchCollisionAndStaleRevisionLeaveNotesAndHistoryUnchanged()
    {
        var track = new InstrumentalTrack { KeyFiles = new() { ["C4"] = "piano.wav" } };
        var messenger = new WeakReferenceMessenger(); var dialogs = new StubInstrumentalTrackDialogService();
        var owner = new WorkstationPageVM(new StubWorkstationSourceService { Load = (_, _) => Task.FromResult(new WorkstationSource("map", "song", new ProjectData { Tracks = [track], UninheritedPoints = TimingTestData.Points([0], [120]) })) }, new MarkerPlaybackCoordinator(new StubWorkstationAudioService(), Task.Delay), new ImmediateUiScheduler(), messenger: messenger, instrumentDialogs: dialogs);
        InstrumentalTrackSnapshot? latest = null; messenger.Register<InstrumentalTrackChangedMessage>(this, (_, m) => latest = m.Snapshot);
        dialogs.Arrangement = (data, _) =>
        {
            var ctx = data.Track.Context; messenger.Send(new PlaceInstrumentalNoteRequestedMessage(ctx, Guid.NewGuid(), "C4", 125, 4));
            var before = latest!; var note = before.Notes.Single();
            messenger.Send(new ReplaceInstrumentalNotesRequestedMessage(ctx, Guid.NewGuid(), before.Revision, [note, note with { Id = Guid.NewGuid() }], [note.Id]));
            Assert.That(track.Notes.Count, Is.EqualTo(1)); Assert.That(latest!.Revision, Is.EqualTo(before.Revision));
            messenger.Send(new ReplaceInstrumentalNotesRequestedMessage(ctx, Guid.NewGuid(), before.Revision - 1, [], [note.Id])); Assert.That(track.Notes.Count, Is.EqualTo(1));
            messenger.Send(new ReplayInstrumentalNoteHistoryRequestedMessage(ctx, Guid.NewGuid(), false)); Assert.That(track.Notes, Is.Empty);
            messenger.Send(new ReplayInstrumentalNoteHistoryRequestedMessage(ctx, Guid.NewGuid(), true)); Assert.That(latest!.Notes.Single(), Is.EqualTo(note));
            return Task.CompletedTask;
        };
        try { await owner.LoadAsync("project.json", default); owner.AcknowledgePresentationReady(owner.LoadGeneration); await owner.ViewArrangementCommand.ExecuteAsync(track); }
        finally { await owner.DeactivateAsync(); messenger.UnregisterAll(this); }
    }

    [Test]
    public async Task UndoRetainsIdentityAndMappingAcrossReopen()
    {
        var track = new InstrumentalTrack { KeyFiles = new() { ["C4"] = "old.wav" } };
        var messenger = new WeakReferenceMessenger(); var dialogs = new StubInstrumentalTrackDialogService();
        var owner = new WorkstationPageVM(new StubWorkstationSourceService { Load = (_, _) => Task.FromResult(new WorkstationSource("map", "song", new ProjectData { Tracks = [track], UninheritedPoints = TimingTestData.Points([0], [120]) })) }, new MarkerPlaybackCoordinator(new StubWorkstationAudioService(), Task.Delay), new ImmediateUiScheduler(), messenger: messenger, instrumentDialogs: dialogs);
        InstrumentalTrackSnapshot? latest = null;
        messenger.Register<InstrumentalTrackChangedMessage>(this, (_, m) => latest = m.Snapshot);
        Guid originalId = default;
        dialogs.Arrangement = (data, _) =>
        {
            var context = data.Track.Context;
            messenger.Send(new PlaceInstrumentalNoteRequestedMessage(context, Guid.NewGuid(), "C4", 125, 4));
            originalId = latest!.Notes.Single().Id;
            messenger.Send(new RemoveInstrumentalNoteRequestedMessage(context, Guid.NewGuid(), originalId));
            Assert.That(latest.CanUndo, Is.True);
            return Task.CompletedTask;
        };
        try
        {
            await owner.LoadAsync("project.json", default); owner.AcknowledgePresentationReady(owner.LoadGeneration);
            await owner.ViewArrangementCommand.ExecuteAsync(track);
            dialogs.Arrangement = (data, _) =>
            {
                Assert.That(data.Track.CanUndo, Is.True);
                messenger.Send(new SetInstrumentalKeyMappingRequestedMessage(data.Track.Context, Guid.NewGuid(), "C4", "new.wav"));
                messenger.Send(new ReplayInstrumentalNoteHistoryRequestedMessage(data.Track.Context, Guid.NewGuid(), false));
                Assert.That(latest!.Notes.Single().Id, Is.EqualTo(originalId));
                Assert.That(latest.KeyFiles["C4"], Is.EqualTo("new.wav"));
                Assert.That(latest.CanRedo, Is.True);
                Assert.That(owner.CanUndo, Is.False);
                return Task.CompletedTask;
            };
            await owner.ViewArrangementCommand.ExecuteAsync(track);
        }
        finally { await owner.DeactivateAsync(); messenger.UnregisterAll(this); }
    }
}