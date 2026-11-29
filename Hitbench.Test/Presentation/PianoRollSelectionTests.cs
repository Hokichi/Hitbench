using Hitbench.Resources.CustomControls;
using Hitbench.Resources.DataModels;
using System.Windows;
using System.Windows.Input;

namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA)]
public class PianoRollSelectionTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void SelectPianoClickSeeksOnlyOnEmptyGridWithMovingMarker(bool isStatic)
    {
        var locked = new InstrumentalNoteSnapshot(Guid.NewGuid(), "C4", 1400, true);
        var note = new InstrumentalNoteSnapshot(Guid.NewGuid(), "C4", 1500);
        var roll = new PianoRollView
        {
            IsAdditionMode = false,
            IsPlaybackMarkerStatic = isStatic,
            Notes = [locked, note],
            Duration = TimeSpan.FromSeconds(10),
            ContentWidth = 1000,
            HorizontalOffset = 100,
            KeyColumnWidth = 80,
            LaneHeight = 36,
            VerticalOffset = 71 * 36,
            UninheritedPoints = TimingTestData.Points([0], [120])
        };
        UiTestPump.Layout(roll, 400, 150);
        var requests = new List<TimeSpan>();
        roll.ClickSeekRequested += requests.Add;
        var empty = new Point(98.8, 18);
        Assert.That(roll.BeginPointerInteraction(empty), Is.True);
        Assert.That(roll.CompletePointerInteraction(), Is.True);
        Assert.That(requests, Has.Count.EqualTo(isStatic ? 0 : 1));
        if (!isStatic)
            Assert.That(Math.Abs((requests.Single() - TimeSpan.FromMilliseconds(1188)).Ticks), Is.LessThanOrEqualTo(1));

        foreach (var item in new[] { locked, note })
        {
            var bounds = roll.GetNoteBounds(item);
            var hit = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
            Assert.That(roll.BeginPointerInteraction(hit), Is.True);
            Assert.That(roll.CompletePointerInteraction(), Is.True);
        }
        roll.BeginPointerInteraction(empty, ModifierKeys.Control);
        roll.CompletePointerInteraction();
        roll.BeginPointerInteraction(empty);
        roll.UpdatePointerPosition(new Point(105, 60));
        roll.CompletePointerInteraction();
        roll.BeginPointerInteraction(empty);
        roll.CancelInteraction();
        Assert.That(roll.CompletePointerInteraction(), Is.False);
        Assert.That(requests, Has.Count.EqualTo(isStatic ? 0 : 1));
    }

    [Test]
    public void EnterAndControlEnterFindOffGridNotes()
    {
        var later = new InstrumentalNoteSnapshot(Guid.NewGuid(), "C4", 1090);
        var early = new InstrumentalNoteSnapshot(Guid.NewGuid(), "C4", 1040);
        var locked = new InstrumentalNoteSnapshot(Guid.NewGuid(), "C4", 1010, true);
        var next = new InstrumentalNoteSnapshot(Guid.NewGuid(), "C4", 1125);
        var roll = new PianoRollView
        {
            IsAdditionMode = false,
            Notes = [later, locked, early, next],
            Duration = TimeSpan.FromSeconds(10),
            ContentWidth = 1000,
            HorizontalOffset = 100,
            LaneHeight = 36,
            VerticalOffset = 71 * 36,
            UninheritedPoints = TimingTestData.Points([0], [120])
        };
        UiTestPump.Layout(roll, 400, 150);
        roll.InitializeActiveCell();
        var selections = new List<InstrumentalNoteSelectionRequestedEventArgs>();
        roll.NoteSelectionRequested += (_, e) =>
        {
            selections.Add(e);
            roll.SelectedNoteIds = e.NoteIds;
            roll.SelectedNoteId = e.AnchorId;
        };
        roll.HandleEditorKey(Key.Enter, ModifierKeys.None, false);
        Assert.That(selections.Last().NoteIds, Is.EqualTo(new[] { early.Id }));
        roll.HandleEditorKey(Key.Enter, ModifierKeys.Control, false);
        Assert.That(selections.Last().NoteIds, Is.Empty);

        var onGrid = new InstrumentalNoteSnapshot(Guid.NewGuid(), "C4", 1000);
        roll.Notes = [later, early, onGrid];
        roll.HandleEditorKey(Key.Enter, ModifierKeys.None, false);
        Assert.That(selections.Last().NoteIds, Is.EqualTo(new[] { onGrid.Id }));
    }

    [Test]
    public void KeyboardSelectionExcludesTheRoundedStartOfTheNextInterval()
    {
        var nearEnd = new InstrumentalNoteSnapshot(Guid.NewGuid(), "C4", 144);
        var next = new InstrumentalNoteSnapshot(Guid.NewGuid(), "D4", 146);
        var roll = new PianoRollView
        {
            IsAdditionMode = false,
            Notes = [nearEnd, next],
            Duration = TimeSpan.FromSeconds(10),
            ContentWidth = 1000,
            Subdivision = 3,
            LaneHeight = 36,
            VerticalOffset = 69 * 36,
            UninheritedPoints = TimingTestData.Points([0], [137])
        };
        UiTestPump.Layout(roll, 400, 150);
        roll.InitializeActiveCell();
        var selections = new List<InstrumentalNoteSelectionRequestedEventArgs>();
        roll.NoteSelectionRequested += (_, e) => selections.Add(e);
        roll.HandleEditorKey(Key.Enter, ModifierKeys.None, false);
        Assert.That(selections.Last().NoteIds, Is.Empty);
        roll.HandleEditorKey(Key.Down, ModifierKeys.None, false);
        roll.HandleEditorKey(Key.Down, ModifierKeys.None, false);
        roll.HandleEditorKey(Key.Enter, ModifierKeys.None, false);
        Assert.That(selections.Last().NoteIds, Is.EqualTo(new[] { nearEnd.Id }));
    }

    [Test]
    public void KeyMouseDownHighlightsUntilInteractionEnds()
    {
        var roll = new PianoRollView { KeyColumnWidth = 80, Duration = TimeSpan.FromSeconds(10), ContentWidth = 1000 };
        UiTestPump.Layout(roll, 400, 150);
        string? key = null; roll.KeyPreviewRequested += (_, e) => key = e.Key;
        Assert.That(roll.PreviewKeyAt(new Point(20, 18)), Is.True);
        Assert.That(roll.PressedKey, Is.EqualTo(key));
        roll.CancelInteraction();
        Assert.That(roll.PressedKey, Is.Null);
    }

    [Test]
    public void PlaceholderKeyFollowsDrawPointerAndClearsOnModeChange()
    {
        var roll = new PianoRollView { UninheritedPoints = TimingTestData.Points([0], [120]), Duration = TimeSpan.FromSeconds(10), ContentWidth = 1000, IsAdditionMode = true };
        UiTestPump.Layout(roll, 400, 150);
        roll.UpdatePointerPosition(new Point(122, 54));
        Assert.That(roll.PlaceholderKey, Is.Not.Null);
        roll.IsAdditionMode = false;
        Assert.That(roll.PlaceholderKey, Is.Null);
    }

    [Test]
    public void HorizontalArrowsLeaveTimelineNavigationToOwner()
    {
        var roll = new PianoRollView { CanEdit = true };
        Assert.That(roll.HandleEditorKey(Key.Left, ModifierKeys.None, false), Is.False);
        Assert.That(roll.HandleEditorKey(Key.Right, ModifierKeys.None, false), Is.False);
    }

    [Test]
    public void RightRemovalTargetsOnlyClickedNoteInSelectedFormation()
    {
        var a = new InstrumentalNoteSnapshot(Guid.NewGuid(), "C4", 1000); var b = new InstrumentalNoteSnapshot(Guid.NewGuid(), "C#4", 1250);
        var roll = new PianoRollView { Notes = [a, b], SelectedNoteIds = [a.Id, b.Id], UninheritedPoints = TimingTestData.Points([0], [120]), Duration = TimeSpan.FromSeconds(10), ContentWidth = 1000, HorizontalOffset = 50, VerticalOffset = 70 * 36 }; UiTestPump.Layout(roll, 400, 150);
        InstrumentalNoteEditRequestedEventArgs? request = null; roll.NoteEditRequested += (_, e) => request = e;
        Assert.That(roll.RemoveNoteAt(new Point(127, 54)), Is.True); Assert.That(request!.NoteIds, Is.EqualTo(new[] { a.Id }));
    }

    [Test]
    public void SnapshotChangeCancelsPendingPlacement()
    {
        var roll = new PianoRollView { UninheritedPoints = TimingTestData.Points([0], [120]), Duration = TimeSpan.FromSeconds(10), ContentWidth = 1000 }; UiTestPump.Layout(roll, 400, 150);
        var count = 0; roll.NoteEditRequested += (_, _) => count++;
        roll.BeginPointerInteraction(new Point(122, 54)); roll.Notes = [new(Guid.NewGuid(), "C4", 500)];
        Assert.That(roll.CompletePointerInteraction(), Is.False); Assert.That(count, Is.Zero);
    }

    [Test]
    public void ControlClickAndRectangleSelectionCommitIdsWithoutEdits()
    {
        var a = new InstrumentalNoteSnapshot(Guid.NewGuid(), "C4", 1000); var b = new InstrumentalNoteSnapshot(Guid.NewGuid(), "C#4", 1250);
        var roll = new PianoRollView { Notes = [a, b], SelectedNoteIds = [a.Id], UninheritedPoints = TimingTestData.Points([0], [120]), Duration = TimeSpan.FromSeconds(10), ContentWidth = 1000, HorizontalOffset = 50, VerticalOffset = 70 * 36, IsAdditionMode = false }; UiTestPump.Layout(roll, 400, 150);
        InstrumentalNoteSelectionRequestedEventArgs? selection = null; var edits = 0; roll.NoteSelectionRequested += (_, e) => selection = e; roll.NoteEditRequested += (_, _) => edits++;
        roll.BeginPointerInteraction(new Point(152, 18), ModifierKeys.Control); roll.CompletePointerInteraction(); Assert.That(selection!.NoteIds, Is.EquivalentTo(new[] { a.Id, b.Id }));
        roll.BeginPointerInteraction(new Point(100, 5)); roll.UpdatePointerPosition(new Point(170, 80)); roll.CompletePointerInteraction(); Assert.That(selection.NoteIds, Is.EquivalentTo(new[] { a.Id, b.Id })); Assert.That(edits, Is.Zero);
    }

    [Test]
    public void FocusEntryKeepsViewportAndSelectionModeCannotPlace()
    {
        var roll = new PianoRollView { UninheritedPoints = TimingTestData.Points([0], [120]), Duration = TimeSpan.FromSeconds(10), ContentWidth = 1000, VerticalOffset = 30 * 36, HorizontalOffset = 50, IsAdditionMode = false };
        UiTestPump.Layout(roll, 400, 150); var vertical = roll.VerticalOffset; var horizontal = roll.HorizontalOffset;
        roll.InitializeActiveCell(); Assert.That(roll.VerticalOffset, Is.EqualTo(vertical)); Assert.That(roll.HorizontalOffset, Is.EqualTo(horizontal));
        var requests = new List<InstrumentalNoteEditRequestedEventArgs>(); roll.NoteEditRequested += (_, e) => requests.Add(e);
        roll.BeginPointerInteraction(new Point(122, 54)); roll.CompletePointerInteraction(); roll.HandleEditorKey(Key.Enter, ModifierKeys.None, false);
        Assert.That(requests, Is.Empty);
        roll.IsAdditionMode = true; roll.BeginPointerInteraction(new Point(122, 54)); roll.CompletePointerInteraction();
        Assert.That(requests.Single().Key, Is.EqualTo("E7"));
    }
}