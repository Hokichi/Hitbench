using System.Windows;
using System.Windows.Input;
using Hitbench.Resources.CustomControls;
using Hitbench.Resources.DataModels;

namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA)]
public sealed class PianoRollDragTests
{
    [TestCase(false, false, true)]
    [TestCase(false, true, false)]
    [TestCase(true, false, false)]
    [TestCase(true, true, true)]
    public void DragUsesLiveControlStateInEitherMode(bool addition, bool startWithControl, bool alreadySelected)
    {
        var a = Note("C4", 1000);
        var b = Note("C#4", 1250);
        var roll = CreateRoll(a, b);
        roll.IsAdditionMode = addition;
        roll.SelectedNoteIds = alreadySelected ? [a.Id, b.Id] : [b.Id];
        var edits = new List<InstrumentalNoteEditRequestedEventArgs>();
        roll.NoteEditRequested += (_, e) => edits.Add(e);
        var start = Center(roll, a);
        var end = new Point(start.X + 75, start.Y);
        var initial = startWithControl ? ModifierKeys.Control : ModifierKeys.None;
        var final = startWithControl ? ModifierKeys.None : ModifierKeys.Control;

        Assert.That(roll.BeginPointerInteraction(start, initial), Is.True);
        roll.UpdatePointerPosition(end, initial);
        Assert.That(roll.IsDragSourceHidden(a), Is.EqualTo(!startWithControl));
        roll.UpdateDragModifiers(final);
        Assert.That(roll.IsDragSourceHidden(a), Is.EqualTo(startWithControl));
        Assert.That(roll.IsDragSourceHidden(b), Is.EqualTo(alreadySelected && startWithControl));
        Assert.That(roll.DropSilhouetteNotes.Select(note => note.Id),
            Is.EquivalentTo(alreadySelected ? new[] { a.Id, b.Id } : [a.Id]));
        Assert.That(roll.CompletePointerInteraction(end, final), Is.True);

        var edit = edits.Single();
        Assert.That(edit.Kind, Is.EqualTo(startWithControl ? InstrumentalNoteEditKind.DragMove : InstrumentalNoteEditKind.DragCopy));
        Assert.That(edit.NoteIds, Is.EquivalentTo(alreadySelected ? new[] { a.Id, b.Id } : [a.Id]));
        Assert.That(roll.IsDragSourceHidden(a), Is.False);
        Assert.That(roll.DropSilhouetteNotes, Is.Empty);
    }

    [Test]
    public void MouseUpUsesFinalPointAndModifier()
    {
        var a = Note("C4", 1000);
        var roll = CreateRoll(a);
        var edits = new List<InstrumentalNoteEditRequestedEventArgs>();
        roll.NoteEditRequested += (_, e) => edits.Add(e);
        var start = Center(roll, a);
        var move = new Point(start.X + 50, start.Y);
        var release = new Point(start.X + 100, start.Y - roll.LaneHeight);

        roll.BeginPointerInteraction(start);
        roll.UpdatePointerPosition(move);
        roll.CompletePointerInteraction(release, ModifierKeys.Control);
        var edit = edits.Single();
        Assert.That(edit.Kind, Is.EqualTo(InstrumentalNoteEditKind.DragCopy));
        Assert.That(edit.Key, Is.EqualTo("C#4"));
        Assert.That(edit.RequestedMilliseconds, Is.EqualTo(2000).Within(0.001));

        roll.BeginPointerInteraction(start);
        roll.UpdatePointerPosition(move);
        roll.CompletePointerInteraction(new Point(roll.KeyColumnWidth - 1, release.Y), ModifierKeys.None);
        Assert.That(edits, Has.Count.EqualTo(1));
    }

    [Test]
    public void ScrollingReprojectsDropWithoutLosingGrabOffset()
    {
        var a = Note("C4", 1000);
        var b = Note("C#4", 1250);
        var roll = CreateRoll(a, b);
        roll.SelectedNoteIds = [a.Id, b.Id];
        var center = Center(roll, a);
        var start = new Point(center.X + 5, center.Y);
        var pointer = new Point(start.X + 56, start.Y);
        roll.BeginPointerInteraction(start);
        roll.UpdatePointerPosition(pointer);
        Assert.That(roll.DropSilhouetteNotes.Select(note => (note.Key, note.Timestamp)),
            Is.EqualTo(new[] { ("C4", 1500), ("C#4", 1750) }));

        roll.HorizontalOffset += 25;
        roll.VerticalOffset += roll.LaneHeight;
        Assert.That(roll.DropSilhouetteNotes.Select(note => (note.Key, note.Timestamp)),
            Is.EqualTo(new[] { ("B3", 1750), ("C4", 2000) }));
    }

    [Test]
    public void InvalidDropClearsThenRecovers()
    {
        var a = Note("C4", 1000);
        var b = Note("C4", 1250);
        var top = Note("B9", 1500);
        var roll = CreateRoll(a, b, top);
        roll.SelectedNoteIds = [a.Id, b.Id];
        var start = Center(roll, a);
        var partialOverlap = new Point(start.X + 25, start.Y);
        roll.BeginPointerInteraction(start);
        roll.UpdatePointerPosition(partialOverlap);
        Assert.That(roll.DropSilhouetteNotes, Has.Count.EqualTo(2));
        roll.UpdateDragModifiers(ModifierKeys.Control);
        Assert.That(roll.DropSilhouetteNotes, Is.Empty);
        roll.UpdatePointerPosition(new Point(start.X + 75, start.Y), ModifierKeys.Control);
        Assert.That(roll.DropSilhouetteNotes, Has.Count.EqualTo(2));
        roll.CancelInteraction();

        roll.SelectedNoteIds = [a.Id, top.Id];
        roll.BeginPointerInteraction(start);
        roll.UpdatePointerPosition(new Point(start.X + 75, start.Y - roll.LaneHeight));
        Assert.That(roll.DropSilhouetteNotes, Is.Empty);
        roll.UpdatePointerPosition(new Point(start.X + 75, start.Y));
        Assert.That(roll.DropSilhouetteNotes, Has.Count.EqualTo(2));
    }

    [TestCase("cancel")]
    [TestCase("disabled")]
    [TestCase("timing")]
    [TestCase("snapshot")]
    public void CancellationRestoresSourcesAndStopsEditing(string reason)
    {
        var a = Note("C4", 1000);
        var roll = CreateRoll(a);
        var start = Center(roll, a);
        var end = new Point(start.X + 75, start.Y);
        var edits = 0;
        roll.NoteEditRequested += (_, _) => edits++;
        roll.BeginPointerInteraction(start);
        roll.UpdatePointerPosition(end);
        Assert.That(roll.IsDragSourceHidden(a), Is.True);
        switch (reason)
        {
            case "cancel": roll.CancelInteraction(); break;
            case "disabled": roll.IsEnabled = false; break;
            case "timing": roll.Subdivision = 8; break;
            case "snapshot": roll.Notes = [a]; break;
        }
        Assert.That(roll.IsDragSourceHidden(a), Is.False);
        Assert.That(roll.DropSilhouetteNotes, Is.Empty);
        Assert.That(roll.CompletePointerInteraction(end, ModifierKeys.None), Is.False);
        Assert.That(edits, Is.Zero);
    }

    [Test]
    public void AdditionModeOnlyPreviewsAndPlacesFreeCells()
    {
        var a = Note("C4", 1000);
        var roll = CreateRoll(a);
        roll.IsAdditionMode = true;
        roll.ContentWidth = 4000;
        UiTestPump.Layout(roll, 650, 180);
        var edits = new List<InstrumentalNoteEditRequestedEventArgs>();
        roll.NoteEditRequested += (_, e) => edits.Add(e);
        var center = Center(roll, a);
        var occupied = new Point(center.X + 25, center.Y);
        var empty = new Point(center.X + 70, center.Y);
        roll.UpdatePointerPosition(occupied);
        Assert.That(roll.PlaceholderKey, Is.Null);
        roll.BeginPointerInteraction(occupied);
        roll.CompletePointerInteraction();
        Assert.That(edits, Is.Empty);

        roll.UpdatePointerPosition(empty);
        Assert.That(roll.PlaceholderKey, Is.EqualTo(a.Key));
        roll.BeginPointerInteraction(empty);
        roll.UpdatePointerPosition(new Point(empty.X + 50, empty.Y));
        roll.CompletePointerInteraction();
        Assert.That(edits, Is.Empty);
    }

    private static InstrumentalNoteSnapshot Note(string key, int timestamp) => new(Guid.NewGuid(), key, timestamp);

    private static PianoRollView CreateRoll(params InstrumentalNoteSnapshot[] notes)
    {
        const double laneHeight = 36;
        var roll = new PianoRollView
        {
            Notes = notes,
            UninheritedPoints = TimingTestData.Points([0], [120]),
            Duration = TimeSpan.FromSeconds(10),
            ContentWidth = 1000,
            LaneHeight = laneHeight,
            VerticalOffset = 68 * laneHeight,
            IsAdditionMode = false
        };
        UiTestPump.Layout(roll, 460, 180);
        return roll;
    }

    private static Point Center(PianoRollView roll, InstrumentalNoteSnapshot note)
    {
        var bounds = roll.GetNoteBounds(note);
        return new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
    }
}
