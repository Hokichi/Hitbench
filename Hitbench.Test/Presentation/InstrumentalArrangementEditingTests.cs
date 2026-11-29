using CommunityToolkit.Mvvm.Messaging;
using Hitbench.Resources.DataModels;
using Hitbench.Resources.Messages;
using Hitbench.ViewModels.Popups;

namespace Hitbench.Test.Presentation;

public class InstrumentalArrangementEditingTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task DragDropPreservesFormationAndIdentity(bool copy)
    {
        var a = new InstrumentalNoteSnapshot(Guid.NewGuid(), "C4", 1000);
        var b = new InstrumentalNoteSnapshot(Guid.NewGuid(), "E4", 1250);
        var locked = new InstrumentalNoteSnapshot(Guid.NewGuid(), "G4", 1500, true);
        await CheckDropAsync([a, b, locked], (vm, requests) =>
        {
            vm.DropNotes([a.Id, b.Id, locked.Id], a.Id, "D4", 2060, copy);
            var edit = requests.Single();
            var destination = edit.DesiredNotes.Where(note => edit.AffectedNoteIds.Contains(note.Id)).ToArray();
            Assert.That(destination.Select(note => (note.Key, note.Timestamp)),
                Is.EqualTo(new[] { ("D4", 2000), ("F#4", 2250) }));
            Assert.That(edit.DesiredNotes, Does.Contain(locked));
            if (copy)
            {
                Assert.That(edit.DesiredNotes, Does.Contain(a).And.Contain(b));
                Assert.That(destination.Select(note => note.Id), Has.None.EqualTo(a.Id).And.None.EqualTo(b.Id));
            }
            else Assert.That(edit.AffectedNoteIds, Is.EqualTo(new[] { a.Id, b.Id }));
            Assert.That(edit.DesiredNotes, Has.Count.EqualTo(copy ? 5 : 3));
        });
    }

    [Test]
    public async Task DragDropKeepsWholeFormationInBounds()
    {
        var a = new InstrumentalNoteSnapshot(Guid.NewGuid(), "C4", 1000);
        var b = new InstrumentalNoteSnapshot(Guid.NewGuid(), "B9", 1250);
        await CheckDropAsync([a, b], (vm, requests) =>
        {
            vm.DropNotes([a.Id, b.Id], a.Id, "C#4", 2000, false);
            Assert.That(requests, Is.Empty);
            vm.DropNotes([a.Id, b.Id], a.Id, "C4", 9950, false);
            Assert.That(requests.Single().DesiredNotes.Select(note => note.Timestamp), Is.EqualTo(new[] { 9625, 9875 }));
        });
    }

    [Test]
    public async Task DragCopyRejectsPartialOverlapButMoveAllowsItsOwnCells()
    {
        var a = new InstrumentalNoteSnapshot(Guid.NewGuid(), "C4", 1000);
        var b = new InstrumentalNoteSnapshot(Guid.NewGuid(), "C4", 1250);
        var locked = new InstrumentalNoteSnapshot(Guid.NewGuid(), "D4", 1250, true);
        await CheckDropAsync([a, b, locked], (vm, requests) =>
        {
            vm.DropNotes([a.Id, b.Id], a.Id, "C4", 1250, true);
            Assert.That(vm.ErrorMessage, Is.Not.Null);
            vm.DropNotes([a.Id, b.Id], a.Id, "D4", 1250, false);
            Assert.That(requests, Is.Empty);
            vm.DropNotes([a.Id, b.Id], a.Id, "C4", 1250, false);
            Assert.That(requests.Single().DesiredNotes, Is.EqualTo(new[]
            {
                a with { Timestamp = 1250 }, b with { Timestamp = 1500 }, locked
            }));
        });
    }

    [Test]
    public Task DragDropRequiresAUsableBeat()
    {
        var note = new InstrumentalNoteSnapshot(Guid.NewGuid(), "C4", 1000);
        return CheckDropAsync([note], (vm, requests) =>
        {
            vm.DropNotes([note.Id], note.Id, "D4", 2000, true);
            Assert.That(requests, Is.Empty);
        }, hasTiming: false);
    }

    private async Task CheckDropAsync(InstrumentalNoteSnapshot[] notes,
        Action<InstrumentalArrangementDrawerVM, List<ReplaceInstrumentalNotesRequestedMessage>> assert, bool hasTiming = true)
    {
        var context = new InstrumentalTrackContext("project.json", null, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var snapshot = new InstrumentalTrackSnapshot(context, "Piano", 100, new Dictionary<string, string>(), notes, null, 0);
        var messenger = new WeakReferenceMessenger();
        var requests = new List<ReplaceInstrumentalNotesRequestedMessage>();
        messenger.Register<ReplaceInstrumentalNotesRequestedMessage>(this, (_, message) => requests.Add(message));
        var vm = new InstrumentalArrangementDrawerVM(InstrumentalArrangementTestContext.Create(
            snapshot, hasTiming ? TimingTestData.Points([0], [120]) : [], TimeSpan.Zero, 4, 32), messenger, new ImmediateUiScheduler());
        try
        {
            await vm.InitializeAsync(default);
            assert(vm, requests);
        }
        finally
        {
            await vm.DeactivateAsync();
            messenger.UnregisterAll(this);
        }
    }

    [Test]
    public async Task MixedSelectionsCannotCopyOrDeleteReadOnlyNotes()
    {
        var ctx = new InstrumentalTrackContext("project.json", null, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var locked = new InstrumentalNoteSnapshot(Guid.NewGuid(), "C4", 100, true);
        var editable = new InstrumentalNoteSnapshot(Guid.NewGuid(), "D4", 200);
        var snap = new InstrumentalTrackSnapshot(ctx, "Piano", 100, new Dictionary<string, string>(), [locked, editable], null, 0);
        var messenger = new WeakReferenceMessenger();
        ReplaceInstrumentalNotesRequestedMessage? request = null;
        messenger.Register<ReplaceInstrumentalNotesRequestedMessage>(this, (_, m) => request = m);
        var vm = new InstrumentalArrangementDrawerVM(InstrumentalArrangementTestContext.Create(snap, [0], [120], TimeSpan.Zero, 4, 32), messenger, new ImmediateUiScheduler());
        try
        {
            await vm.InitializeAsync(default);
            vm.SetNoteSelection([locked.Id, editable.Id], locked.Id);
            Assert.That(vm.SelectedNoteIds, Is.EqualTo(new[] { editable.Id }));
            vm.RemoveNotes([locked.Id, editable.Id]);
            Assert.That(request!.DesiredNotes, Is.EqualTo(new[] { locked }));
            request = null;
            vm.MoveNotes([locked.Id], locked.Id, "D4", 300);
            Assert.That(request, Is.Null);
        }
        finally { await vm.DeactivateAsync(); messenger.UnregisterAll(this); }
    }

    [Test]
    public async Task GroupMovementPreservesSpacingAndRejectsPitchOverflow()
    {
        var ctx = new InstrumentalTrackContext("project.json", null, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var a = new InstrumentalNoteSnapshot(Guid.NewGuid(), "A9", 146); var b = new InstrumentalNoteSnapshot(Guid.NewGuid(), "B9", 292);
        var snap = new InstrumentalTrackSnapshot(ctx, "Piano", 100, new Dictionary<string, string>(), [a, b], null, 0);
        var messenger = new WeakReferenceMessenger(); var requests = new List<ReplaceInstrumentalNotesRequestedMessage>(); messenger.Register<ReplaceInstrumentalNotesRequestedMessage>(this, (_, m) => requests.Add(m));
        var vm = new InstrumentalArrangementDrawerVM(InstrumentalArrangementTestContext.Create(snap, [0], [137], TimeSpan.Zero, 3, 32), messenger, new ImmediateUiScheduler());
        try
        {
            await vm.InitializeAsync(default); vm.MoveNotes([a.Id, b.Id], a.Id, "A#9", 146); Assert.That(requests, Is.Empty); Assert.That(vm.ErrorMessage, Is.Not.Null);
            vm.MoveNotes([a.Id, b.Id], a.Id, "A9", 60000d / 137 / 3 * 2); var moved = requests.Single().DesiredNotes;
            Assert.That(moved[1].Timestamp - moved[0].Timestamp, Is.EqualTo(146)); Assert.That(moved[0].Timestamp, Is.EqualTo(292)); await vm.DeactivateAsync(); vm.RemoveNotes([a.Id]); Assert.That(requests.Count, Is.EqualTo(1)); Assert.That(vm.SelectAllNotesCommand.CanExecute(null), Is.False);
        }
        finally { await vm.DeactivateAsync(); messenger.UnregisterAll(this); }
    }

    [Test]
    public async Task SelectionAndCopyPreserveFormationAtMarker()
    {
        var ctx = new InstrumentalTrackContext("project.json", null, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var a = new InstrumentalNoteSnapshot(Guid.NewGuid(), "C4", 125);
        var b = new InstrumentalNoteSnapshot(Guid.NewGuid(), "E4", 625);
        var snap = new InstrumentalTrackSnapshot(ctx, "Piano", 100, new Dictionary<string, string>(), [a, b], null, 0);
        var messenger = new WeakReferenceMessenger(); ReplaceInstrumentalNotesRequestedMessage? request = null;
        messenger.Register<ReplaceInstrumentalNotesRequestedMessage>(this, (_, m) => request = m);
        var vm = new InstrumentalArrangementDrawerVM(InstrumentalArrangementTestContext.Create(snap, [0], [120], TimeSpan.Zero, 4, 32), messenger, new ImmediateUiScheduler());
        try
        {
            await vm.InitializeAsync(default);
            vm.SetNoteSelection([a.Id, b.Id], a.Id);
            vm.CopyNotesCommand.Execute(null); messenger.Send(new OHsInstrumentalTimelineChangedMessage(new(ctx, 1, TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(9750), false, true, true, TimingTestData.Points([0], [120]), 32, 3, false, null))); vm.PasteNotesCommand.Execute(null);
            Assert.That(request!.DesiredNotes.Count, Is.EqualTo(3));
            var pasted = request.DesiredNotes.Last(); Assert.That(pasted.Key, Is.EqualTo("C4")); Assert.That(pasted.Timestamp, Is.EqualTo(9750)); Assert.That(pasted.Id, Is.Not.EqualTo(a.Id));
        }
        finally { await vm.DeactivateAsync(); messenger.UnregisterAll(this); }
    }
}