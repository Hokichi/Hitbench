using Hitbench.Core.Entities;
using Hitbench.Resources.Messages;
using Hitbench.Services;
using Hitbench.ViewModels.Shell;

namespace Hitbench.Test.Presentation;

public class WorkstationControlPointMarkerTests
{
    [Test]
    public async Task ControlPointNavigationUsesStrictDistinctTargetsAndUpdatesAvailability()
    {
        var project = new ProjectData
        {
            UninheritedPoints = TimingTestData.Points([-100], [120]),
            ControlPoints = [new() { Timestamp = 500 }, new() { Timestamp = 500 },
                new() { Timestamp = 1500, IsDisabled = true }, new() { Timestamp = 10001 }]
        };
        var first = TimeSpan.FromMilliseconds(500);
        var second = TimeSpan.FromMilliseconds(1500);
        var audio = new StubWorkstationAudioService { MapSeekPosition = p => p == first ? p.Add(TimeSpan.FromTicks(-100)) : p };
        var owner = WorkstationControlPointStateTests.Create(project, audio);
        var next = owner.NextControlPointCommand;
        var previous = owner.PreviousControlPointCommand;
        try
        {
            Assert.That(next.CanExecute(null) || previous.CanExecute(null), Is.False);
            await WorkstationControlPointStateTests.Ready(owner);
            Assert.That(previous.CanExecute(null), Is.False);
            await next.ExecuteAsync(null);
            Assert.That(owner.Position, Is.EqualTo(first.Add(TimeSpan.FromTicks(-100))));
            await next.ExecuteAsync(null);
            Assert.That(owner.Position, Is.EqualTo(second));
            Assert.That(next.CanExecute(null), Is.False);
            await previous.ExecuteAsync(null);
            Assert.That(owner.Position, Is.EqualTo(first.Add(TimeSpan.FromTicks(-100))));
            Assert.That(next.CanExecute(null), Is.True);
            var changed = 0;
            next.CanExecuteChanged += (_, _) => changed++;
            var state = owner.ControlPointsState!;
            owner.DeleteControlPointCommand.Execute(new DeleteControlPointRequestedMessage(state.Context, state.Points.Single(p => p.Timestamp == 1500).Id));
            Assert.That(changed, Is.Positive);
            Assert.That(next.CanExecute(null), Is.False);
        }
        finally { await owner.DeactivateAsync(); }
        Assert.That(next.CanExecute(null) || previous.CanExecute(null), Is.False);
    }

    [Test]
    public async Task LoadedAndEditedTimestampSnapshotsAreImmutableDistinctAndLive()
    {
        var project = new ProjectData
        {
            UninheritedPoints = TimingTestData.Points([0], [120]),
            ControlPoints =
            [new() { Timestamp = 500, Volume = 50 }, new() { Timestamp = 500, Volume = 75 }, new() { Timestamp = 1500, Volume = 20 }]
        };
        var owner = WorkstationControlPointStateTests.Create(project, new());
        try
        {
            await WorkstationControlPointStateTests.Ready(owner); var initial = owner.ControlPointsState!;
            var points = initial.Points.Where(p => !p.IsOffsetAnchor).ToArray();
            var original = owner.ControlPointTimestamps;
            Assert.That(original, Is.EqualTo(new[] { 0, 500, 1500 })); Assert.That(((IList<int>)original).IsReadOnly, Is.True);
            owner.DeleteControlPointCommand.Execute(new DeleteControlPointRequestedMessage(initial.Context, points[0].Id));
            Assert.That(owner.ControlPointTimestamps, Is.SameAs(original));
            owner.DeleteControlPointCommand.Execute(new DeleteControlPointRequestedMessage(initial.Context, points[1].Id));
            Assert.That(owner.ControlPointTimestamps, Is.EqualTo(new[] { 0, 1500 })); Assert.That(original, Is.EqualTo(new[] { 0, 500, 1500 }));
            owner.SetControlPointCommand.Execute(new SetControlPointRequestedMessage(initial.Context, points[2].Id, 35, "Drum"));
            Assert.That(owner.ControlPointTimestamps, Is.EqualTo(new[] { 0, 1500 }));
            owner.DeleteControlPointCommand.Execute(new DeleteControlPointRequestedMessage(initial.Context, points[2].Id));
            Assert.That(owner.ControlPointTimestamps, Is.EqualTo(new[] { 0 }));
        }
        finally { await owner.DeactivateAsync(); }
    }

    [Test]
    public async Task ReloadFailureClearsPreviousTimestampPresentation()
    {
        var source = new StubWorkstationSourceService
        {
            Load = (path, _) => path == "old.json"
            ? Task.FromResult(new WorkstationSource("map", "song", new ProjectData { ControlPoints = [new() { Timestamp = 1000 }] }))
            : Task.FromException<WorkstationSource>(new IOException("Missing project."))
        };
        var owner = new WorkstationPageVM(source, new MarkerPlaybackCoordinator(new StubWorkstationAudioService(), Task.Delay), new ImmediateUiScheduler());
        try
        {
            await owner.LoadAsync("old.json", default); Assert.That(owner.ControlPointTimestamps, Is.EqualTo(new[] { 1000 }));
            await owner.LoadAsync("missing.json", default); Assert.That(owner.ControlPointTimestamps, Is.Empty);
        }
        finally { await owner.DeactivateAsync(); }
    }
}