using CommunityToolkit.Mvvm.Messaging;
using Hitbench.Core.Entities;
using Hitbench.Resources.DataModels;
using Hitbench.Resources.Messages;
using Hitbench.Services;
using Hitbench.Services.FileSystem;
using Hitbench.Services.ProjectFiles;
using Hitbench.ViewModels.Shell;

namespace Hitbench.Test.Presentation;

public sealed class WorkstationOffsetResnapTests
{
    private static readonly DateTimeOffset SavedAt = new(2020, 1, 2, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset EditedAt = SavedAt.AddDays(1);
    private static readonly TimeSpan TimeoutAfter = TimeSpan.FromSeconds(5);

    [TestCase(true, 475, 600, 725)]
    [TestCase(false, 500, 625, 750)]
    public async Task WritesTheNewOffsetWithTheChosenTimestamps(bool resnap, int sampleTime, int noteTime, int controlPointTime)
    {
        var root = Directory.CreateTempSubdirectory("offset-resnap-");
        var song = root.CreateSubdirectory("song");
        var path = Path.Combine(root.FullName, "project.json");
        var project = new ProjectData
        {
            BeatmapPath = song.FullName,
            LastChanged = SavedAt,
            UninheritedPoints = [new() { Offset = 0, BPM = 120 }],
            Tracks =
            [
                new Track { SelectedSampleFileName = "hit.wav", Samples = [new() { FileName = "hit.wav", Timestamp = 500 }] },
                new InstrumentalTrack
                {
                    KeyFiles = new() { ["C4"] = "piano.wav" },
                    Notes = [new() { Key = "C4", Timestamp = 625 }, new() { Key = "D4", Timestamp = 700, IsReadOnly = true }]
                },
                new Track { SelectedSampleFileName = "missing.wav", Samples = [new() { FileName = "missing.wav", Timestamp = 590 }] }
            ],
            ControlPoints = [new() { Timestamp = 0, Volume = 72 }, new() { Timestamp = 100, Volume = 83 }, new() { Timestamp = 750, Volume = 68 }]
        };
        var prompts = new List<(int Old, int New)>();
        var dialog = new StubOHsOffsetResnapDialogService
        {
            Confirm = (oldOffset, newOffset, _) =>
            {
                prompts.Add((oldOffset, newOffset));
                return Task.FromResult(resnap);
            }
        };
        var audio = new StubWorkstationAudioService();
        var samples = new StubSampleFileService(["hit.wav", "piano.wav"]);
        var messenger = new WeakReferenceMessenger();
        var arrangements = new TaskCompletionSource<InstrumentalEditorContext>();
        var instrumentDialogs = new StubInstrumentalTrackDialogService
        {
            Arrangement = (context, token) =>
            {
                arrangements.TrySetResult(context);
                return Task.Delay(System.Threading.Timeout.Infinite, token);
            }
        };
        var clock = new ManualTimeProvider();
        clock.SetUtcNow(EditedAt);
        var vm = new WorkstationPageVM(new WorkstationSourceService(samples),
            new MarkerPlaybackCoordinator(audio, Task.Delay), new ImmediateUiScheduler(),
            sampleFiles: samples, projectFiles: new ProjectFileService(root.FullName),
            messenger: messenger, instrumentDialogs: instrumentDialogs, timeProvider: clock, offsetResnapDialog: dialog);
        try
        {
            File.WriteAllText(Path.Combine(song.FullName, "a.osu"),
                "[General]\nAudioFilename: song.wav\n[TimingPoints]\n100,500,4,1,0,100,1,0\n");
            File.WriteAllText(Path.Combine(song.FullName, "song.wav"), "stub audio");
            File.WriteAllText(path, ProjectDataSerializer.Serialize(project));
            vm.SelectedSubdivisionIndex = 3;

            await vm.LoadAsync(path, default);

            Assert.That(vm.LoadPhase, Is.EqualTo(ProjectLoadPhase.AwaitingPresentation));
            Assert.That(prompts, Is.EqualTo(new[] { (0, 100) }));
            var saved = ProjectDataSerializer.Deserialize(File.ReadAllText(path));
            Assert.That(saved.UninheritedPoints.Single().Offset, Is.EqualTo(100));
            Assert.That(saved.LastChanged, Is.EqualTo(resnap ? EditedAt : SavedAt));
            Assert.That(vm.Project!.LastChanged, Is.EqualTo(saved.LastChanged));
            Assert.That(saved.Tracks[0].Samples.Single().Timestamp, Is.EqualTo(sampleTime));
            Assert.That(saved.Tracks[2].Samples.Single().Timestamp, Is.EqualTo(590));
            Assert.That(((InstrumentalTrack)saved.Tracks[1]).Notes.Select(note => note.Timestamp), Is.EqualTo(new[] { noteTime, 700 }));
            Assert.That(saved.ControlPoints.Single(point => point.Volume == 68).Timestamp, Is.EqualTo(controlPointTime));
            Assert.That(saved.ControlPoints.Single(saved.IsOffsetControlPoint).Volume, Is.EqualTo(83));
            Assert.That(saved.ControlPoints.Single(point => point.Volume == 72).Timestamp, Is.EqualTo(0));
            Assert.That(audio.ControlPoints.Any(point => point.Timestamp == controlPointTime), Is.True);
            Assert.That(audio.SampleUpdates.Single().Single(item => item.FileName == "hit.wav").Timestamp, Is.EqualTo(sampleTime));
            Assert.That(audio.SampleUpdates.Single().Single(item => item.FileName == "piano.wav").Timestamp, Is.EqualTo(noteTime));

            if (resnap)
            {
                vm.AcknowledgePresentationReady(vm.LoadGeneration);
                var sample = vm.Tracks[0].Samples.Single();
                var instrument = (InstrumentalTrack)vm.Tracks[1];
                var showing = vm.ViewArrangementCommand.ExecuteAsync(instrument);
                var context = await arrangements.Task.WaitAsync(TimeoutAfter);
                messenger.Send(new ReplayInstrumentalNoteHistoryRequestedMessage(context.Track.Context, Guid.NewGuid(), false));
                Assert.That(instrument.Notes.Single(note => note.Key == "C4").Timestamp, Is.EqualTo(625));
                Assert.That(sample.Timestamp, Is.EqualTo(500));
                Assert.That(vm.Project.ControlPoints.Single(point => point.Volume == 68).Timestamp, Is.EqualTo(750));
                Assert.That(vm.CanUndo, Is.False);
                Assert.That(vm.Project.UninheritedPoints.Single().Offset, Is.EqualTo(100));
                await vm.SettleInstrumentalEditorAsync();
                await showing;
            }
            else
            {
                await vm.LoadAsync(path, default);
                Assert.That(vm.LoadPhase, Is.EqualTo(ProjectLoadPhase.AwaitingPresentation));
                Assert.That(prompts, Is.EqualTo(new[] { (0, 100) }));
                Assert.That(vm.Tracks[0].Samples.Single().Timestamp, Is.EqualTo(500));
            }
        }
        finally
        {
            await vm.DeactivateAsync();
            Directory.Delete(root.FullName, true);
        }
    }

    [TestCase(100, 100, false, false, 0)]
    [TestCase(null, 100, false, false, 1)]
    [TestCase(0, null, false, false, 0)]
    [TestCase(0, 100, false, true, 1)]
    [TestCase(0, 100, true, true, 1)]
    public async Task PromptsOnlyForTwoDifferentOffsetsAndWritesOnce(
        int? savedOffset, int? newOffset, bool legacy, bool expectsPrompt, int expectedWrites)
    {
        var prompts = 0;
        var dialog = new StubOHsOffsetResnapDialogService
        {
            Confirm = (_, _, _) =>
            {
                prompts++;
                return Task.FromResult(true);
            }
        };
        var writes = new List<string>();
        var files = CaptureSaves(writes);
        var project = CreateProject(newOffset);
        var source = new WorkstationSource("map", "audio", project, legacy) { SavedTimingOffset = savedOffset };
        var vm = CreateViewModel((_, _) => source, dialog, files);
        try
        {
            await vm.LoadAsync("project.json", default);
            Assert.That(vm.LoadPhase, Is.EqualTo(ProjectLoadPhase.AwaitingPresentation));
            Assert.That(prompts, Is.EqualTo(expectsPrompt ? 1 : 0));
            Assert.That(writes, Has.Count.EqualTo(expectedWrites));
            if (expectedWrites == 1)
            {
                var saved = ProjectDataSerializer.Deserialize(writes.Single(), out var needsMigration);
                Assert.That(needsMigration, Is.False);
                Assert.That(saved.UninheritedPoints.Single().Offset, Is.EqualTo(newOffset));
                Assert.That(saved.LastChanged, Is.EqualTo(SavedAt));
            }
        }
        finally { await vm.DeactivateAsync(); }
    }

    [Test]
    public async Task LoadWaitsForBothTheDecisionAndTheOffsetSave()
    {
        var confirmation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var promptEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var saveEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var saveComplete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var dialog = new StubOHsOffsetResnapDialogService
        {
            Confirm = (_, _, _) => { promptEntered.SetResult(); return confirmation.Task; }
        };
        var files = new StubProjectFileService((_, _, _) => Task.FromResult("unused"))
        {
            Save = (_, _, token) => { saveEntered.SetResult(); return saveComplete.Task.WaitAsync(token); }
        };
        var vm = CreateViewModel((_, _) => new("map", "audio", CreateProject(100)) { SavedTimingOffset = 0 }, dialog, files);
        try
        {
            var load = vm.LoadAsync("project.json", default);
            await promptEntered.Task.WaitAsync(TimeoutAfter);
            Assert.That(vm.LoadPhase, Is.EqualTo(ProjectLoadPhase.PreparingData));
            Assert.That(vm.Project, Is.Null);
            Assert.That(saveEntered.Task.IsCompleted, Is.False);

            confirmation.SetResult(false);
            await saveEntered.Task.WaitAsync(TimeoutAfter);
            Assert.That(load.IsCompleted, Is.False);
            Assert.That(vm.LoadPhase, Is.EqualTo(ProjectLoadPhase.PreparingData));
            Assert.That(vm.CanPlay, Is.False);

            saveComplete.SetResult();
            await load;
            Assert.That(vm.LoadPhase, Is.EqualTo(ProjectLoadPhase.AwaitingPresentation));
        }
        finally
        {
            confirmation.TrySetResult(false);
            saveComplete.TrySetResult();
            await vm.DeactivateAsync();
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task AnObsoleteDecisionCannotResnapOrSave(bool superseded)
    {
        using var cancellation = new CancellationTokenSource();
        var promptEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var confirmation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dialog = new StubOHsOffsetResnapDialogService
        {
            Confirm = (_, _, _) => { promptEntered.SetResult(); return confirmation.Task; }
        };
        var obsolete = CreateProject(100);
        var node = new Sample { FileName = "hit.wav", Timestamp = 500 };
        obsolete.Tracks.Add(new Track { SelectedSampleFileName = "hit.wav", Samples = [node] });
        var current = CreateProject(200);
        var writes = new List<string>();
        var vm = CreateViewModel((path, _) => path == "old.json"
            ? new("old map", "old audio", obsolete) { SavedTimingOffset = 0 }
            : new("new map", "new audio", current), dialog, CaptureSaves(writes));
        try
        {
            var oldLoad = vm.LoadAsync("old.json", cancellation.Token);
            await promptEntered.Task.WaitAsync(TimeoutAfter);
            if (superseded)
                await vm.LoadAsync("new.json", default);
            else
                cancellation.Cancel();

            confirmation.SetResult(true);
            await oldLoad;
            Assert.That(writes, Is.Empty);
            Assert.That(node.Timestamp, Is.EqualTo(500));
            Assert.That(vm.LoadPhase, Is.EqualTo(superseded ? ProjectLoadPhase.AwaitingPresentation : ProjectLoadPhase.Cancelled));
            if (superseded)
                Assert.That(vm.Project, Is.SameAs(current));
        }
        finally
        {
            confirmation.TrySetResult(false);
            await vm.DeactivateAsync();
        }
    }

    [Test]
    public async Task UnusableGridStillStoresTheOffsetWithoutMovingObjects()
    {
        var root = Directory.CreateTempSubdirectory("offset-resnap-invalid-grid-");
        var song = root.CreateSubdirectory("song");
        var path = Path.Combine(root.FullName, "project.json");
        var project = CreateProject(0);
        project.BeatmapPath = song.FullName;
        project.Tracks.Add(new Track { SelectedSampleFileName = "hit.wav", Samples = [new() { FileName = "hit.wav", Timestamp = 500 }] });
        var dialog = new StubOHsOffsetResnapDialogService { Confirm = (_, _, _) => Task.FromResult(true) };
        var vm = new WorkstationPageVM(new WorkstationSourceService(new StubSampleFileService([])),
            new MarkerPlaybackCoordinator(new StubWorkstationAudioService(), Task.Delay), new ImmediateUiScheduler(),
            projectFiles: new ProjectFileService(root.FullName), offsetResnapDialog: dialog);
        try
        {
            File.WriteAllText(Path.Combine(song.FullName, "a.osu"),
                "[General]\nAudioFilename: song.wav\n[TimingPoints]\n100,240001,4,1,0,100,1,0\n");
            File.WriteAllText(Path.Combine(song.FullName, "song.wav"), "stub audio");
            File.WriteAllText(path, ProjectDataSerializer.Serialize(project));

            await vm.LoadAsync(path, default);
            Assert.That(vm.LoadPhase, Is.EqualTo(ProjectLoadPhase.AwaitingPresentation));
            Assert.That(vm.ErrorMessage, Does.Contain("grid"));
            var saved = ProjectDataSerializer.Deserialize(File.ReadAllText(path));
            Assert.That(saved.UninheritedPoints.Single().Offset, Is.EqualTo(100));
            Assert.That(saved.UninheritedPoints.Single().BPM, Is.Zero);
            Assert.That(saved.Tracks.Single().Samples.Single().Timestamp, Is.EqualTo(500));
            Assert.That(saved.LastChanged, Is.EqualTo(SavedAt));
        }
        finally
        {
            await vm.DeactivateAsync();
            Directory.Delete(root.FullName, true);
        }
    }

    [Test]
    public async Task RequiredWriteFailurePreventsPresentationReadiness()
    {
        var files = new StubProjectFileService((_, _, _) => Task.FromResult("unused"))
        {
            Save = (_, _, _) => Task.FromException(new IOException("offset write failed"))
        };
        var vm = CreateViewModel((_, _) => new("map", "audio", CreateProject(100)) { SavedTimingOffset = 0 },
            new StubOHsOffsetResnapDialogService(), files);
        try
        {
            await vm.LoadAsync("project.json", default);
            vm.AcknowledgePresentationReady(vm.LoadGeneration);
            Assert.That(vm.LoadPhase, Is.EqualTo(ProjectLoadPhase.Failed));
            Assert.That(vm.ErrorMessage, Is.EqualTo("offset write failed"));
            Assert.That(vm.CanPlay, Is.False);
        }
        finally { await vm.DeactivateAsync(); }
    }

    private static ProjectData CreateProject(int? offset) => new()
    {
        LastChanged = SavedAt,
        UninheritedPoints = offset is int value ? [new() { Offset = value, BPM = 120 }] : [],
        ControlPoints = offset is int anchor ? [new() { Timestamp = anchor }] : []
    };

    private static StubProjectFileService CaptureSaves(List<string> writes) => new((_, _, _) => Task.FromResult("unused"))
    {
        Save = (_, json, _) => { writes.Add(json); return Task.CompletedTask; }
    };

    private static WorkstationPageVM CreateViewModel(Func<string, CancellationToken, WorkstationSource> load,
        StubOHsOffsetResnapDialogService dialog, IProjectFileService files) => new(
            new StubWorkstationSourceService { Load = (path, token) => Task.FromResult(load(path, token)) },
            new MarkerPlaybackCoordinator(new StubWorkstationAudioService(), Task.Delay), new ImmediateUiScheduler(),
            projectFiles: files, offsetResnapDialog: dialog);
}