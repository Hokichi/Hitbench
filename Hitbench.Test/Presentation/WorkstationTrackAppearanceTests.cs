using Hitbench.Core.Entities;
using Hitbench.Resources.DataModels;
using Hitbench.Services;
using Hitbench.ViewModels.Shell;

namespace Hitbench.Test.Presentation;

public class WorkstationTrackAppearanceTests
{
    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public async Task ManualCreationInsertsDefaultsBeforePrompt(bool piano, bool save)
    {
        var entered = new TaskCompletionSource<OHsTrackAppearanceRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<OHsTrackAppearanceResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dialogs = new StubOHsTrackAppearanceDialogService
        {
            Request = (request, _) => { entered.TrySetResult(request); return release.Task; }
        };
        Track? persisted = null;
        var files = new StubProjectFileService((_, _, _) => Task.FromResult("unused"))
        {
            Save = (_, json, _) =>
            {
                persisted = Hitbench.Services.ProjectFiles.ProjectDataSerializer.Deserialize(json).Tracks.Single();
                return Task.CompletedTask;
            }
        };
        var vm = new WorkstationPageVM(new StubWorkstationSourceService(),
            new MarkerPlaybackCoordinator(new StubWorkstationAudioService(), Task.Delay), new ImmediateUiScheduler(),
            projectFiles: files, trackAppearanceDialog: dialogs, saveDelay: (_, _) => Task.CompletedTask);

        try
        {
            await vm.LoadAsync("project.json", default);
            vm.AcknowledgePresentationReady(vm.LoadGeneration);
            var command = piano ? vm.AddPianoTrackCommand : vm.AddSampleTrackCommand;
            command.Execute(null);
            var track = vm.Tracks.Single();
            Assert.That(vm.Project!.Tracks.Single(), Is.SameAs(track));
            Assert.That(vm.SelectedTrack, Is.SameAs(track));
            Assert.That(track is InstrumentalTrack, Is.EqualTo(piano));
            if (!piano) Assert.That(vm.IsDefaultSampleAvailable(track), Is.False);

            var request = await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.That((request.Name, request.Color), Is.EqualTo(("New Track", (string?)null)));
            Assert.That(vm.AddSampleTrackCommand.CanExecute(null), Is.False);
            Assert.That(vm.AddPianoTrackCommand.CanExecute(null), Is.False);
            command.Execute(null);
            Assert.That(vm.Tracks.Single(), Is.SameAs(track));

            release.SetResult(save ? new("#abcdef") { Name = "Lead" } : null);
            await vm.FlushSavesAsync();
            var expected = save ? ("Lead", "#ABCDEF") : ("New Track", (string?)null);
            Assert.That((track.Name, track.Color), Is.EqualTo(expected));
            Assert.That((persisted!.Name, persisted.Color), Is.EqualTo(expected));
            Assert.That(vm.AddSampleTrackCommand.CanExecute(null), Is.True);
            Assert.That(vm.AddPianoTrackCommand.CanExecute(null), Is.True);
        }
        finally
        {
            release.TrySetResult(null);
            await vm.DeactivateAsync();
        }
    }

    [Test]
    public async Task NavigationKeepsInsertedDefaultsAndRejectsLateAppearance()
    {
        var entered = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<OHsTrackAppearanceResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dialog = new StubOHsTrackAppearanceDialogService
        {
            Request = (_, token) => { entered.TrySetResult(token); return release.Task; }
        };
        var vm = new WorkstationPageVM(new StubWorkstationSourceService(),
            new MarkerPlaybackCoordinator(new StubWorkstationAudioService(), Task.Delay), new ImmediateUiScheduler(),
            trackAppearanceDialog: dialog);

        try
        {
            await vm.LoadAsync("project.json", default);
            vm.AcknowledgePresentationReady(vm.LoadGeneration);
            var original = vm.Project!;
            vm.AddPianoTrackCommand.Execute(null);
            var token = await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

            await vm.LoadAsync("other.json", default);
            vm.AcknowledgePresentationReady(vm.LoadGeneration);
            Assert.That(token.IsCancellationRequested, Is.True);
            release.SetResult(new("#ABCDEF") { Name = "Lead" });
            await vm.FlushSavesAsync();

            var track = original.Tracks.Single();
            Assert.That((track.Name, track.Color), Is.EqualTo(("New Track", (string?)null)));
            Assert.That(vm.Tracks, Is.Empty);
        }
        finally
        {
            release.TrySetResult(null);
            await vm.DeactivateAsync();
        }
    }

    [TestCase(false, null, true)]
    [TestCase(true, null, true)]
    [TestCase(false, "#abcdef", true)]
    [TestCase(true, "#abcdef", true)]
    [TestCase(false, null, false)]
    [TestCase(true, null, false)]
    public async Task CombinedMetadataSavePublishesCoherentPayload(bool instrumental, string? color, bool changed)
    {
        Track track = instrumental ? new InstrumentalTrack { Name = "Old" } : new Track { Name = "Old" };
        var expectedName = changed ? "New" : "Old";
        var writes = 0;
        var files = new StubProjectFileService((_, _, _) => Task.FromResult("unused"))
        {
            Save = (_, json, _) =>
            {
                var saved = Hitbench.Services.ProjectFiles.ProjectDataSerializer.Deserialize(json).Tracks[0];
                Assert.That(saved.Name, Is.EqualTo(expectedName));
                Assert.That(saved.Color, Is.EqualTo(color?.ToUpperInvariant()));
                writes++; return Task.CompletedTask;
            }
        };
        var vm = new WorkstationPageVM(new StubWorkstationSourceService { Load = (_, _) => Task.FromResult(new WorkstationSource("map", "song", new ProjectData { Tracks = [track], UninheritedPoints = TimingTestData.Points([0], [120]), ControlPoints = [new()] })) },
            new MarkerPlaybackCoordinator(new StubWorkstationAudioService(), Task.Delay), new ImmediateUiScheduler(), projectFiles: files,
            trackAppearanceDialog: new StubOHsTrackAppearanceDialogService { Request = (_, _) => Task.FromResult<OHsTrackAppearanceResult?>(new(color) { Name = expectedName }) });
        try
        {
            await vm.LoadAsync("project.json", default); vm.AcknowledgePresentationReady(vm.LoadGeneration);
            await vm.ChangeTrackColorCommand.ExecuteAsync(track); await vm.FlushSavesAsync();
            Assert.That(track.Name, Is.EqualTo(expectedName)); Assert.That(track.Color, Is.EqualTo(color?.ToUpperInvariant()));
            Assert.That(writes, Is.EqualTo(changed ? 1 : 0));
        }
        finally { await vm.DeactivateAsync(); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task CombinedSaveWaitsForSuccessfulFolderRename(bool fails)
    {
        var track = new InstrumentalTrack { Name = "Piano", Color = null, FolderName = "Piano" };
        var gate = new TaskCompletionSource<string>();
        var entered = new TaskCompletionSource();
        var files = new StubSampleFileService([]) { FolderRename = (_, _, _, _, _) => { entered.SetResult(); return gate.Task; } };
        var vm = new WorkstationPageVM(new StubWorkstationSourceService { Load = (_, _) => Task.FromResult(new WorkstationSource("map", "song", new ProjectData { Tracks = [track], UninheritedPoints = TimingTestData.Points([0], [120]) })) },
            new MarkerPlaybackCoordinator(new StubWorkstationAudioService(), Task.Delay), new ImmediateUiScheduler(), sampleFiles: files,
            trackAppearanceDialog: new StubOHsTrackAppearanceDialogService
            {
                Request = (request, _) =>
                {
                    Assert.That(request.Name, Is.EqualTo("Piano"));
                    return Task.FromResult<OHsTrackAppearanceResult?>(new("#abcdef") { Name = "Soft" });
                }
            });
        try
        {
            await vm.LoadAsync("project.json", default); vm.AcknowledgePresentationReady(vm.LoadGeneration);
            var edit = vm.ChangeTrackColorCommand.ExecuteAsync(track);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.That(track.Name, Is.EqualTo("Piano")); Assert.That(track.Color, Is.Null);
            if (fails) gate.SetException(new IOException("move failed")); else gate.SetResult("Soft");
            await edit;
            Assert.That(track.Name, Is.EqualTo(fails ? "Piano" : "Soft"));
            Assert.That(track.Color, Is.EqualTo(fails ? null : "#ABCDEF"));
        }
        finally { gate.TrySetResult("Soft"); await vm.DeactivateAsync(); }
    }

    [Test]
    public async Task ColorSaveNeverChangesTrackName()
    {
        var track = new Track { Name = "Keep" };
        var vm = new WorkstationPageVM(new StubWorkstationSourceService
        {
            Load = (_, _) => Task.FromResult(
            new WorkstationSource("map", "song", new ProjectData { Tracks = [track] }))
        },
            new MarkerPlaybackCoordinator(new StubWorkstationAudioService(), Task.Delay), new ImmediateUiScheduler(),
            trackAppearanceDialog: new StubOHsTrackAppearanceDialogService
            {
                Request = (_, _) =>
                Task.FromResult<OHsTrackAppearanceResult?>(new("#123456"))
            });
        try
        {
            await vm.LoadAsync("project.json", default); vm.AcknowledgePresentationReady(vm.LoadGeneration);
            await vm.ChangeTrackColorCommand.ExecuteAsync(track);
            Assert.That(track.Name, Is.EqualTo("Keep"));
            Assert.That(track.Color, Is.EqualTo("#123456"));
        }
        finally { await vm.DeactivateAsync(); }
    }

    [Test]
    public async Task RemovedTrackDuringFolderMoveCannotRewriteOtherTrackReferences()
    {
        var track = new InstrumentalTrack { Name = "Piano", FolderName = "Piano", KeyFiles = new() { ["C3"] = "Piano/C3.wav" } };
        var other = new Track { Samples = [new() { FileName = "Piano/C3.wav" }] };
        WorkstationPageVM? owner = null;
        var files = new StubSampleFileService(["Piano/C3.wav"])
        {
            FolderRename = async (_, _, _, _, _) =>
        { await Task.Yield(); owner!.Tracks.Remove(track); return "Soft Piano"; }
        };
        owner = new WorkstationPageVM(new StubWorkstationSourceService { Load = (_, _) => Task.FromResult(new WorkstationSource("map", "song", new ProjectData { Tracks = [track, other], UninheritedPoints = TimingTestData.Points([0], [120]) })) },
            new MarkerPlaybackCoordinator(new StubWorkstationAudioService(), Task.Delay), new ImmediateUiScheduler(), sampleFiles: files,
            trackAppearanceDialog: new StubOHsTrackAppearanceDialogService { Request = (_, _) => Task.FromResult<OHsTrackAppearanceResult?>(new("#123456")) });
        try
        {
            await owner.LoadAsync("project.json", default); owner.AcknowledgePresentationReady(owner.LoadGeneration);
            owner.BeginTrackRenameCommand.Execute(track); owner.TrackNameDraft = "Soft Piano";
            await owner.CommitTrackRenameAsync(track);
            Assert.That(other.Samples[0].FileName, Is.EqualTo("Piano/C3.wav"));
            Assert.That(track.Name, Is.EqualTo("Piano"));
        }
        finally { await owner.DeactivateAsync(); }
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public async Task AcceptedMappedTrackRenameSettlesOpenDrawer(int kind)
    {
        var track = new InstrumentalTrack { Name = "Piano", FolderName = "Piano", KeyFiles = new() { ["C3"] = "Piano/C3.wav" } };
        var entered = new TaskCompletionSource();
        var settled = false;
        async Task Drawer(CancellationToken token)
        {
            entered.TrySetResult();
            try { await Task.Delay(Timeout.Infinite, token); }
            finally { settled = true; }
        }
        var files = new StubSampleFileService(["Piano/C3.wav"])
        {
            FolderRename = (_, _, _, _, _) =>
        { Assert.That(settled, Is.True); return Task.FromResult("Soft Piano"); }
        };
        var dialogs = new StubInstrumentalTrackDialogService { Arrangement = (_, token) => Drawer(token), Mapping = (_, token) => Drawer(token) };
        var vm = new WorkstationPageVM(new StubWorkstationSourceService { Load = (_, _) => Task.FromResult(new WorkstationSource("map", "song", new ProjectData { Tracks = [track], UninheritedPoints = TimingTestData.Points([0], [120]) })) },
            new MarkerPlaybackCoordinator(new StubWorkstationAudioService(), Task.Delay), new ImmediateUiScheduler(), sampleFiles: files,
            messenger: new CommunityToolkit.Mvvm.Messaging.WeakReferenceMessenger(), instrumentDialogs: dialogs,
            sampleDialog: new StubSampleFileDialogService((string?)null), sampleManagementDialog: new StubSampleManagementDialogService { Present = (_, token) => Drawer(token) },
            trackAppearanceDialog: new StubOHsTrackAppearanceDialogService { Request = (_, _) => Task.FromResult<OHsTrackAppearanceResult?>(new("#123456")) });
        try
        {
            await vm.LoadAsync("project.json", default); vm.AcknowledgePresentationReady(vm.LoadGeneration);
            var drawer = kind == 2 ? vm.ManageSamplesCommand.ExecuteAsync(null) : kind == 1 ? vm.KeysMappingCommand.ExecuteAsync(track) : vm.ViewArrangementCommand.ExecuteAsync(track);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            vm.BeginTrackRenameCommand.Execute(track); vm.TrackNameDraft = "Soft Piano";
            try { await vm.CommitTrackRenameAsync(track).WaitAsync(TimeSpan.FromSeconds(2)); }
            finally { await vm.SettleWorkstationDrawersAsync(); }
            await drawer;
            await vm.ChangeTrackColorCommand.ExecuteAsync(track);
            Assert.That(track.KeyFiles["C3"], Is.EqualTo("Soft Piano/C3.wav"));
            Assert.That(track.Color, Is.EqualTo("#123456"));
        }
        finally { await vm.DeactivateAsync(); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ColorSavePreservesNameAndFailureUsesExistingRecovery(bool fails)
    {
        var track = new Track { Name = "Old" }; var writes = 0;
        var files = new StubProjectFileService((_, _, _) => Task.FromResult("unused"))
        {
            Save = (_, json, _) =>
            {
                writes++; var saved = Hitbench.Services.ProjectFiles.ProjectDataSerializer.Deserialize(json).Tracks[0];
                Assert.That(saved.Name, Is.EqualTo("Old")); Assert.That(saved.Color, Is.EqualTo("#123456"));
                return fails ? Task.FromException(new IOException("save failed")) : Task.CompletedTask;
            }
        };
        var vm = new WorkstationPageVM(new StubWorkstationSourceService { Load = (_, _) => Task.FromResult(new WorkstationSource("map", "song", new ProjectData { Tracks = [track], UninheritedPoints = TimingTestData.Points([0], [120]) })) }, new MarkerPlaybackCoordinator(new StubWorkstationAudioService(), Task.Delay), new ImmediateUiScheduler(), projectFiles: files, trackAppearanceDialog: new StubOHsTrackAppearanceDialogService { Request = (_, _) => Task.FromResult<OHsTrackAppearanceResult?>(new("#123456")) });
        try
        {
            await vm.LoadAsync("project.json", default); vm.AcknowledgePresentationReady(vm.LoadGeneration);
            await vm.ChangeTrackColorCommand.ExecuteAsync(track);
            if (fails) Assert.ThrowsAsync<IOException>(async () => await vm.FlushSavesAsync()); else await vm.FlushSavesAsync();
            Assert.That(writes, Is.EqualTo(1)); Assert.That(track.Name, Is.EqualTo("Old")); Assert.That(track.Color, Is.EqualTo("#123456"));
        }
        finally { files.Save = (_, _, _) => Task.CompletedTask; try { await vm.DeactivateAsync(); } catch (IOException) { } }
    }

    [TestCase("cancel")]
    [TestCase("reload")]
    [TestCase("deactivate")]
    [TestCase("invalid")]
    public async Task IgnoresCancelledStaleAndInvalidResults(string action)
    {
        var track = new Track { Name = "Old" }; var completion = new TaskCompletionSource<OHsTrackAppearanceResult?>();
        var source = new StubWorkstationSourceService { Load = (_, _) => Task.FromResult(new WorkstationSource("map", "song", new ProjectData { Tracks = [track], UninheritedPoints = TimingTestData.Points([0], [120]) })) };
        var vm = new WorkstationPageVM(source, new MarkerPlaybackCoordinator(new StubWorkstationAudioService(), Task.Delay), new ImmediateUiScheduler(), trackAppearanceDialog: new StubOHsTrackAppearanceDialogService { Request = (_, _) => completion.Task });
        try
        {
            await vm.LoadAsync("project.json", default); vm.AcknowledgePresentationReady(vm.LoadGeneration);
            var edit = vm.ChangeTrackColorCommand.ExecuteAsync(track);
            Task? settle = null;
            if (action == "reload") settle = vm.LoadAsync("other.json", default);
            if (action == "deactivate") settle = vm.DeactivateAsync();
            completion.SetResult(action == "cancel" ? null : new(action == "invalid" ? "bad" : "#123456"));
            await edit; if (settle is not null) await settle;
            Assert.That(track.Name, Is.EqualTo("Old")); Assert.That(track.Color, Is.Null);
        }
        finally { completion.TrySetResult(null); await vm.DeactivateAsync(); }
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    public async Task CommitsOnlyAcceptedLiveDraft(bool removed, bool instrumental)
    {
        Track track = instrumental ? new InstrumentalTrack { Name = "Old" } : new Track { Name = "Old" };
        var completion = new TaskCompletionSource<OHsTrackAppearanceResult?>();
        var dialog = new StubOHsTrackAppearanceDialogService { Request = (_, _) => completion.Task };
        var source = new StubWorkstationSourceService { Load = (_, _) => Task.FromResult(new WorkstationSource("map", "song", new ProjectData { Tracks = [track], UninheritedPoints = TimingTestData.Points([0], [120]) })) };
        var vm = new WorkstationPageVM(source, new MarkerPlaybackCoordinator(new StubWorkstationAudioService(), Task.Delay), new ImmediateUiScheduler(), trackAppearanceDialog: dialog);
        try
        {
            await vm.LoadAsync("project.json", default); vm.AcknowledgePresentationReady(vm.LoadGeneration);
            var edit = vm.ChangeTrackColorCommand.ExecuteAsync(track);
            Assert.That(track.Name, Is.EqualTo("Old"));
            Assert.That(vm.ChangeTrackColorCommand.CanExecute(track), Is.False);
            if (removed) vm.Tracks.Remove(track);
            completion.SetResult(new("#abcdef")); await edit;
            Assert.That(track.Name, Is.EqualTo("Old"));
            Assert.That(track.Color, Is.EqualTo(removed ? null : "#ABCDEF"));
        }
        finally { completion.TrySetResult(null); await vm.DeactivateAsync(); }
    }

    [Test]
    public async Task ConfiguredSampleAppearanceAppliesImmediatelyAndFlushes()
    {
        var track = new Track { Name = "Original", SelectedSampleFileName = "a.wav" };
        Track? persisted = null;
        var projectFiles = new StubProjectFileService((_, _, _) => Task.FromResult("unused"))
        {
            Save = (_, json, _) =>
            {
                persisted = Hitbench.Services.ProjectFiles.ProjectDataSerializer.Deserialize(json).Tracks.Single();
                return Task.CompletedTask;
            }
        };
        var source = new StubWorkstationSourceService
        {
            Load = (_, _) => Task.FromResult(new WorkstationSource("map", "song",
                new ProjectData { Tracks = [track], UninheritedPoints = TimingTestData.Points([0], [120]) }))
        };
        var vm = new WorkstationPageVM(source,
            new MarkerPlaybackCoordinator(new StubWorkstationAudioService(), Task.Delay), new ImmediateUiScheduler(),
            projectFiles: projectFiles);
        try
        {
            await vm.LoadAsync("project.json", default);
            vm.AcknowledgePresentationReady(vm.LoadGeneration);
            var token = vm.BeginSampleConfiguration(track)!.Value;
            Assert.That(vm.TrySetConfiguredTrackName(token, "Lead"), Is.True);
            Assert.That(track.Color, Is.Null);
            Assert.That(vm.TrySetConfiguredTrackColor(token, "#abcdef"), Is.True);
            Assert.That((track.Name, track.Color), Is.EqualTo(("Lead", "#ABCDEF")));
            await vm.FlushSavesAsync();
            Assert.That(persisted, Is.Not.Null);
            Assert.That((persisted!.Name, persisted.Color), Is.EqualTo(("Lead", "#ABCDEF")));
        }
        finally { await vm.DeactivateAsync(); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ConfiguredInstrumentRenameCoalescesAndPreservesColor(bool fails)
    {
        var track = new InstrumentalTrack { Name = "Piano", FolderName = "Piano" };
        var entered = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var files = new StubSampleFileService(["Piano/C3.wav"])
        {
            FolderRename = (_, _, name, _, _) =>
            {
                calls++;
                entered.TrySetResult(name);
                return release.Task;
            }
        };
        var source = new StubWorkstationSourceService
        {
            Load = (_, _) => Task.FromResult(new WorkstationSource("map", "song",
                new ProjectData { Tracks = [track], UninheritedPoints = TimingTestData.Points([0], [120]) }))
        };
        var vm = new WorkstationPageVM(source,
            new MarkerPlaybackCoordinator(new StubWorkstationAudioService(), Task.Delay), new ImmediateUiScheduler(),
            sampleFiles: files, folderRenameDelay: (_, token) => Task.Delay(Timeout.Infinite, token));
        try
        {
            await vm.LoadAsync("project.json", default);
            vm.AcknowledgePresentationReady(vm.LoadGeneration);
            var token = vm.BeginSampleConfiguration(track)!.Value;
            Assert.That(vm.TrySetConfiguredTrackName(token, "L"), Is.True);
            Assert.That(vm.TrySetConfiguredTrackName(token, "Lead"), Is.True);
            Assert.That(vm.GetConfiguredTrackDisplayName(track), Is.EqualTo("Lead"));
            Assert.That(track.Name, Is.EqualTo("Piano"));

            var flush = vm.FlushSavesAsync();
            Assert.That(await entered.Task.WaitAsync(TimeSpan.FromSeconds(2)), Is.EqualTo("Lead"));
            Assert.That(vm.TrySetConfiguredTrackColor(token, "#abcdef"), Is.True);
            if (fails) release.SetException(new IOException("move failed"));
            else release.SetResult("Lead");
            await flush;
            Assert.That(calls, Is.EqualTo(1));
            Assert.That(track.Color, Is.EqualTo("#ABCDEF"));
            Assert.That(track.FolderName, Is.EqualTo(fails ? "Piano" : "Lead"));
            Assert.That(vm.GetConfiguredTrackDisplayName(track), Is.EqualTo(fails ? "Piano" : "Lead"));
            if (fails) Assert.That(vm.ErrorMessage, Does.Contain("move failed"));
        }
        finally
        {
            release.TrySetResult("Lead");
            await vm.DeactivateAsync();
        }
    }
}