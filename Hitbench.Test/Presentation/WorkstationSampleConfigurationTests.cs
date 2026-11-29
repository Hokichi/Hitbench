using Hitbench.Core.Entities;
using Hitbench.Services;
using Hitbench.ViewModels.Shell;

namespace Hitbench.Test.Presentation;

public sealed class WorkstationSampleConfigurationTests
{
    internal static async Task<WorkstationPageVM> CreateAsync(params Track[] tracks)
    {
        var vm = new WorkstationPageVM(new StubWorkstationSourceService
        {
            Load = (_, _) => Task.FromResult(
            new WorkstationSource("map", "song", new ProjectData { Tracks = tracks.ToList(), UninheritedPoints = TimingTestData.Points([0], [120]) }))
        },
            new MarkerPlaybackCoordinator(new StubWorkstationAudioService(), Task.Delay), new ImmediateUiScheduler(),
            sampleFiles: new StubSampleFileService(["a.wav", "b.wav"]), sampleDialog: new StubSampleFileDialogService([]),
            trackRemovalDialog: new StubTrackRemovalDialogService { Confirm = _ => Task.FromResult(true) });
        await vm.LoadAsync("project.json", default);
        vm.AcknowledgePresentationReady(vm.LoadGeneration); vm.IsAdditionMode = true;
        return vm;
    }

    [Test]
    public async Task OpenConfigurationBlocksCreationAcrossTracksButKeepsConfigurationEditable()
    {
        var first = new Track { SelectedSampleFileName = "a.wav" };
        var second = new Track { SelectedSampleFileName = "a.wav" };
        var vm = await CreateAsync(first, second);
        try
        {
            var owner = vm.BeginSampleConfiguration(first);
            Assert.That(owner, Is.Not.Null);
            Assert.That(vm.IsSampleConfigurationOpen, Is.True);
            Assert.That(vm.PlaceSample(first, 125), Is.False);
            Assert.That(vm.PlaceSample(second, 125), Is.False);
            Assert.That(vm.CanImportSample, Is.True);
            vm.SelectSample(first, "b.wav"); vm.SetTrackAddition(first, "Soft"); vm.SetTrackMuted(first, true);
            Assert.That(first.SelectedSampleFileName, Is.EqualTo("b.wav"));
            Assert.That(first.Addition, Is.EqualTo("Soft")); Assert.That(first.IsTrackMuted, Is.True);
            vm.EndSampleConfiguration(owner!.Value);
            Assert.That(vm.PlaceSample(second, 125), Is.True);
        }
        finally { await vm.DeactivateAsync(); }
    }

    [Test]
    public async Task MatchingCloseRestoresCreationAndStaleCloseCannotReleaseNewOwner()
    {
        var track = new Track(); var vm = await CreateAsync(track);
        try
        {
            var old = vm.BeginSampleConfiguration(track)!.Value;
            var current = vm.BeginSampleConfiguration(track)!.Value;
            vm.EndSampleConfiguration(old);
            Assert.That(vm.CanCreateSampleNodes, Is.False);
            vm.EndSampleConfiguration(current);
            Assert.That(vm.CanCreateSampleNodes, Is.True);
            Assert.That(vm.IsSampleConfigurationOpen, Is.False);
        }
        finally { await vm.DeactivateAsync(); }
    }

    [Test]
    public async Task OnlyCurrentProjectTracksCanAcquireConfiguration()
    {
        var instrument = new InstrumentalTrack(); var vm = await CreateAsync(instrument);
        try
        {
            Assert.That(vm.BeginSampleConfiguration(new Track()), Is.Null);
            Assert.That(vm.BeginSampleConfiguration(instrument), Is.Not.Null);
            Assert.That(vm.IsSampleConfigurationOpen, Is.True);
        }
        finally { await vm.DeactivateAsync(); }
    }

    [Test]
    public async Task StaleAppearanceEditsCannotAffectReplacementSession()
    {
        var first = new Track { SelectedSampleFileName = "a.wav" };
        var second = new Track { SelectedSampleFileName = "b.wav" };
        var vm = await CreateAsync(first, second);
        try
        {
            var old = vm.BeginSampleConfiguration(first)!.Value;
            var current = vm.BeginSampleConfiguration(second)!.Value;
            Assert.That(vm.TrySetConfiguredTrackName(old, "Stale"), Is.False);
            Assert.That(vm.TrySetConfiguredTrackColor(old, "#FFFFFF"), Is.False);
            Assert.That(vm.TrySetConfiguredTrackName(current, "Lead"), Is.True);
            Assert.That((second.Name, second.Color), Is.EqualTo(("Lead", (string?)null)));
            Assert.That(vm.TrySetConfiguredTrackColor(current, "#abcdef"), Is.True);
            Assert.That((second.Name, second.Color), Is.EqualTo(("Lead", "#ABCDEF")));
            Assert.That(first.Name, Is.Not.EqualTo("Stale"));
        }
        finally { await vm.DeactivateAsync(); }
    }

    [Test]
    public async Task ModeAndReadinessStillGateCreation()
    {
        var track = new Track(); var vm = await CreateAsync(track);
        try
        {
            vm.IsAdditionMode = false; Assert.That(vm.CanCreateSampleNodes, Is.False);
            vm.IsAdditionMode = true; Assert.That(vm.CanCreateSampleNodes, Is.True);
            vm.IsReturning = true; Assert.That(vm.CanCreateSampleNodes, Is.False);
        }
        finally { await vm.DeactivateAsync(); }
    }

    [Test]
    public async Task ProjectLoadRemovalAndDeactivationReleaseConfiguration()
    {
        var track = new Track(); var vm = await CreateAsync(track);
        try
        {
            vm.BeginSampleConfiguration(track);
            await vm.LoadAsync("replacement.json", default); vm.AcknowledgePresentationReady(vm.LoadGeneration); vm.IsAdditionMode = true;
            Assert.That(vm.IsSampleConfigurationOpen, Is.False);
            vm.BeginSampleConfiguration(track); await vm.RemoveTrackCommand.ExecuteAsync(track);
            Assert.That(vm.IsSampleConfigurationOpen, Is.False);
        }
        finally { await vm.DeactivateAsync(); }
        Assert.That(vm.IsSampleConfigurationOpen, Is.False);
        Assert.That(vm.BeginSampleConfiguration(track), Is.Null);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task DeletingConfiguredTrackRetainsFocusRoutingIdentityAfterConfirmation(bool confirm)
    {
        var track = new Track { SelectedSampleFileName = "a.wav", Samples = [new() { FileName = "a.wav", Timestamp = 100 }] };
        var next = new Track { SelectedSampleFileName = "a.wav" };
        var decision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new StubWorkstationSourceService
        {
            Load = (_, _) => Task.FromResult(new WorkstationSource("map", "song",
                new ProjectData { Tracks = [track, next], UninheritedPoints = TimingTestData.Points([0], [120]) }))
        };
        var vm = new WorkstationPageVM(source, new MarkerPlaybackCoordinator(new StubWorkstationAudioService(), Task.Delay),
            new ImmediateUiScheduler(), trackRemovalDialog: new StubTrackRemovalDialogService { Confirm = _ => decision.Task });
        try
        {
            await vm.LoadAsync("project.json", default);
            vm.AcknowledgePresentationReady(vm.LoadGeneration);
            vm.SelectedTrack = track;
            var token = vm.BeginSampleConfiguration(track)!.Value;
            var receivedRemovalMarker = false;
            vm.Tracks.CollectionChanged += (_, e) =>
            {
                if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Remove)
                    receivedRemovalMarker = vm.IsConfigurationRemoval(track);
            };
            var removal = vm.RemoveTrackCommand.ExecuteAsync(track);
            vm.EndSampleConfiguration(token);
            decision.SetResult(confirm);
            await removal;
            Assert.That(receivedRemovalMarker, Is.EqualTo(confirm));
            Assert.That(vm.IsConfigurationRemoval(track), Is.False);
            Assert.That(vm.Tracks.Contains(track), Is.EqualTo(!confirm));
            Assert.That(vm.SelectedTrack, Is.SameAs(confirm ? next : track));
        }
        finally
        {
            decision.TrySetResult(false);
            await vm.DeactivateAsync();
        }
    }
}