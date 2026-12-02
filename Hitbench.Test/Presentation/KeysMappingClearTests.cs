using CommunityToolkit.Mvvm.Messaging;
using Hitbench.Core.Entities;
using Hitbench.Resources.Messages;
using Hitbench.Services;
using Hitbench.Services.FileSystem;
using Hitbench.Services.ProjectFiles;
using Hitbench.ViewModels.Popups;
using Hitbench.ViewModels.Shell;

namespace Hitbench.Test.Presentation;

public class KeysMappingClearTests
{
    [TestCase(true, true, false)]
    [TestCase(false, true, false)]
    [TestCase(true, false, false)]
    [TestCase(true, true, true)]
    public async Task ClearDeletesOwnedAudioAndPreservesSharedFiles(bool mapped, bool confirm, bool failSave)
    {
        var root = Directory.CreateTempSubdirectory("hitbench-clear-");
        try
        {
            var projectPath = Path.Combine(root.FullName, "project.json");
            var folder = root.CreateSubdirectory("Samples").CreateSubdirectory("Piano");
            var owned = Path.Combine(folder.FullName, "E4H.wav");
            var unused = Path.Combine(folder.FullName, "Unused.wav");
            var shared = Path.Combine(folder.FullName, "Shared.wav");
            var external = Path.Combine(root.FullName, "Samples", "External.wav");
            File.WriteAllBytes(external, [4]);
            var notesFile = Path.Combine(folder.FullName, "notes.txt");
            File.WriteAllText(projectPath, "{}");
            File.WriteAllBytes(owned, [1]); File.WriteAllBytes(unused, [2]); File.WriteAllBytes(shared, [3]);
            File.WriteAllText(notesFile, "notes");
            var track = new InstrumentalTrack { Name = "Piano", FolderName = "Piano", Notes = [new() { Key = "E4", Timestamp = 100 }] };
            if (mapped)
            {
                track.KeyFiles["E4"] = "Piano/E4H.wav";
                track.KeyFiles["F4"] = "External.wav";
            }
            var other = new Track { SelectedSampleFileName = "Piano/Shared.wav" };
            var data = new ProjectData { Tracks = [track, other], UninheritedPoints = TimingTestData.Points([0], [120]) };
            var files = new SampleFileService(root.FullName);
            var projectFiles = new StubProjectFileService((_, _, _) => Task.FromResult(projectPath));
            var actualSave = new ProjectFileService(root.FullName);
            var messenger = new WeakReferenceMessenger();
            var dialogs = new StubInstrumentalTrackDialogService();
            var owner = new WorkstationPageVM(new StubWorkstationSourceService { Load = (_, _) => Task.FromResult(new WorkstationSource("map", "song", data)) },
                new MarkerPlaybackCoordinator(new StubWorkstationAudioService(), Task.Delay), new ImmediateUiScheduler(),
                sampleFiles: files, messenger: messenger, instrumentDialogs: dialogs, projectFiles: projectFiles);
            dialogs.Mapping = async (snapshot, _) =>
            {
                var vm = new KeysMappingDrawerVM(snapshot, messenger, new ImmediateUiScheduler(), files,
                    new StubSampleFileDialogService((string?)null), confirmClearMappings: (_, _) => Task.FromResult(confirm));
                try
                {
                    Assert.That(vm.ClearAllMappingsCommand.CanExecute(null), Is.True);
                    projectFiles.Save = failSave ? (_, _, _) => Task.FromException(new IOException("clear save failed")) : actualSave.SaveAsync;
                    await vm.ClearAllMappingsAsync(default);
                    if (failSave) Assert.That(vm.ErrorMessage, Does.Contain("clear save failed"));
                }
                finally
                {
                    projectFiles.Save = actualSave.SaveAsync;
                    await vm.DeactivateAsync();
                }
            };
            try
            {
                await owner.LoadAsync(projectPath, default);
                owner.AcknowledgePresentationReady(owner.LoadGeneration);
                await owner.FlushSavesAsync();
                await owner.KeysMappingCommand.ExecuteAsync(track);
                var cleared = confirm && !failSave;
                Assert.That(track.KeyFiles.Count, Is.EqualTo(!cleared && mapped ? 2 : 0));
                Assert.That(File.Exists(owned), Is.EqualTo(!cleared));
                Assert.That(File.Exists(unused), Is.EqualTo(!cleared));
                Assert.That(File.ReadAllBytes(shared), Is.EqualTo(new byte[] { 3 }));
                Assert.That(File.ReadAllBytes(external), Is.EqualTo(new byte[] { 4 }));
                Assert.That(File.ReadAllText(notesFile), Is.EqualTo("notes"));
                Assert.That(track.Notes, Has.Count.EqualTo(1));
                if (!cleared) return;
                Assert.That(ProjectDataSerializer.Deserialize(File.ReadAllText(projectPath)).Tracks.OfType<InstrumentalTrack>().Single().KeyFiles, Is.Empty);
                await owner.UndoCommand.ExecuteAsync(null);
                Assert.That(track.KeyFiles.Count, Is.EqualTo(mapped ? 2 : 0));
                Assert.That(File.ReadAllBytes(owned), Is.EqualTo(new byte[] { 1 }));
                Assert.That(File.ReadAllBytes(unused), Is.EqualTo(new byte[] { 2 }));
                await owner.RedoCommand.ExecuteAsync(null);
                Assert.That(File.Exists(owned) || File.Exists(unused), Is.False);
            }
            finally { await owner.DeactivateAsync(); }
        }
        finally { root.Delete(recursive: true); }
    }


    [TestCase(false)]
    [TestCase(true)]
    public async Task ClearHonorsRevisionAndPreservesNotes(bool stale)
    {
        var track = new InstrumentalTrack { KeyFiles = new() { ["C5"] = "piano.wav" }, Notes = [new() { Key = "C5", Timestamp = 125 }] };
        var messenger = new WeakReferenceMessenger();
        var dialogs = new StubInstrumentalTrackDialogService();
        var owner = new WorkstationPageVM(new StubWorkstationSourceService { Load = (_, _) => Task.FromResult(new WorkstationSource("map", "song", new ProjectData { Tracks = [track], UninheritedPoints = TimingTestData.Points([0], [120]) })) }, new MarkerPlaybackCoordinator(new StubWorkstationAudioService(), Task.Delay), new ImmediateUiScheduler(), messenger: messenger, instrumentDialogs: dialogs);
        dialogs.Mapping = (snapshot, _) =>
        {
            messenger.Send(new OHsClearInstrumentalKeyMappingsRequestedMessage(snapshot.Context, Guid.NewGuid(), snapshot.Revision - (stale ? 1 : 0)));
            Assert.That(track.KeyFiles.Count, Is.EqualTo(stale ? 1 : 0));
            Assert.That(track.Notes.Count, Is.EqualTo(1));
            return Task.CompletedTask;
        };
        try { await owner.LoadAsync("project.json", default); owner.AcknowledgePresentationReady(owner.LoadGeneration); await owner.KeysMappingCommand.ExecuteAsync(track); }
        finally { await owner.DeactivateAsync(); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ConfirmationCancelPreservesDraftAndAcceptClearsWithoutDeletingNotes(bool confirm)
    {
        var track = new InstrumentalTrack { KeyFiles = new() { ["C5"] = "piano.wav" }, Notes = [new() { Key = "C5", Timestamp = 125 }] };
        var messenger = new WeakReferenceMessenger(); var dialogs = new StubInstrumentalTrackDialogService();
        var owner = new WorkstationPageVM(new StubWorkstationSourceService { Load = (_, _) => Task.FromResult(new WorkstationSource("map", "song", new ProjectData { Tracks = [track], UninheritedPoints = TimingTestData.Points([0], [120]) })) }, new MarkerPlaybackCoordinator(new StubWorkstationAudioService(), Task.Delay), new ImmediateUiScheduler(), messenger: messenger, instrumentDialogs: dialogs);
        dialogs.Mapping = async (snapshot, _) =>
        {
            var vm = new Hitbench.ViewModels.Popups.KeysMappingDrawerVM(snapshot, messenger, new ImmediateUiScheduler(), new StubSampleFileService([]), new StubSampleFileDialogService((string?)null), confirmClearMappings: (_, _) => Task.FromResult(confirm));
            try
            {
                await vm.SelectKeyAsync("C5"); vm.SelectedEntry!.DraftFileName = "../invalid.wav";
                await vm.ClearAllMappingsCommand.ExecuteAsync(null);
                Assert.That(track.KeyFiles.Count, Is.EqualTo(confirm ? 0 : 1));
                Assert.That(vm.SelectedEntry.DraftFileName, Is.EqualTo(confirm ? "" : "../invalid.wav"));
                Assert.That(track.Notes.Count, Is.EqualTo(1));
            }
            finally { await vm.DeactivateAsync(); }
        };
        try { await owner.LoadAsync("project.json", default); owner.AcknowledgePresentationReady(owner.LoadGeneration); await owner.KeysMappingCommand.ExecuteAsync(track); }
        finally { await owner.DeactivateAsync(); }
    }
}