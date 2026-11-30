using Hitbench.Services.ProjectHistory;

namespace Hitbench.Test.Services;

public class ProjectHistorySequenceTests
{
    [Test]
    public void TrimmingRetainsContiguousSuffixAndReleasesDiscardedEntries()
    {
        var released = new List<int>();
        var history = new ProjectEditHistory(700);
        var first = new ProjectHistoryEntry([new(_ => () => { }, Release: () => released.Add(1))]);
        var second = new ProjectHistoryEntry([new(_ => () => { }, Release: () => released.Add(2))]);
        var third = new ProjectHistoryEntry([new(_ => () => { }, Release: () => released.Add(3))]);
        history.Record(first);
        history.Record(second);
        history.Record(third);
        Assert.That(history.RetainedBytes, Is.LessThanOrEqualTo(700));
        Assert.That(released, Is.EqualTo(new[] { 1 }));
        Assert.That(history.Peek(false), Is.SameAs(third));
        history.Advance(third, false);
        Assert.That(history.Peek(false), Is.SameAs(second));
        Assert.That(history.Peek(true), Is.SameAs(third));
        history.Clear();
        Assert.That(released, Is.EquivalentTo(new[] { 1, 2, 3 }));
    }

    [Test]
    public async Task DiskPayloadRetainsNoteIdentityAndCanBeReleased()
    {
        var directory = Directory.CreateTempSubdirectory("hitbench-note-history-");
        try
        {
            var path = Path.Combine(directory.FullName, "project.json");
            var storage = new ProjectHistoryPayloadStore(path);
            var original = new Hitbench.Resources.DataModels.InstrumentalNoteSnapshot(Guid.NewGuid(), "C4", 125);
            var moved = original with { Timestamp = 250 };
            await storage.WriteNotesAsync(new(3, [original], [moved]), default);
            var actual = await storage.LoadNotesAsync();
            Assert.That(actual.Index, Is.EqualTo(3));
            Assert.That(actual.Before, Is.EqualTo(new[] { original }));
            Assert.That(actual.After, Is.EqualTo(new[] { moved }));
            storage.Release();
            Assert.That(Directory.EnumerateDirectories(directory.FullName, "*", SearchOption.AllDirectories).Count(), Is.EqualTo(1));
        }
        finally { directory.Delete(true); }
    }

    [Test]
    public async Task FailedReplayPreflightAppliesNoComponent()
    {
        var changes = 0;
        var history = new ProjectEditHistory();
        var entry = new ProjectHistoryEntry([new(_ => () => changes++), new(_ => null)]);
        history.Record(entry);
        var apply = await entry.PrepareAsync(false, []);
        Assert.That(apply, Is.Null);
        Assert.That(changes, Is.Zero);
        Assert.That(history.Peek(false), Is.SameAs(entry));
    }
}
