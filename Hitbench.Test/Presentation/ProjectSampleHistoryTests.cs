using CommunityToolkit.Mvvm.Messaging;
using Hitbench.Core.Entities;
using Hitbench.Resources.DataModels;
using Hitbench.Resources.Messages;
using Hitbench.Services;
using Hitbench.Services.FileSystem;
using Hitbench.Services.ProjectFiles;
using Hitbench.ViewModels.Shell;

namespace Hitbench.Test.Presentation;

public class ProjectSampleHistoryTests
{
    [Test]
    public async Task ImportedSampleAndRenameReplayWithoutSource()
    {
        var folder = Directory.CreateTempSubdirectory("hitbench-project-history-");
        try
        {
            var projectPath = Path.Combine(folder.FullName, "project.json");
            var sourcePath = Path.Combine(folder.FullName, "hit.wav");
            await File.WriteAllBytesAsync(sourcePath, [3, 7, 11]);
            var track = new Track { SelectedSampleFileName = "hit.wav" };
            var project = new ProjectData { Tracks = [track], UninheritedPoints = TimingTestData.Points([0], [120]) };
            var projects = new ProjectFileService(folder.FullName);
            await projects.SaveAsync(projectPath, ProjectDataSerializer.Serialize(project), default);
            var source = new StubWorkstationSourceService { Load = (_, _) => Task.FromResult(new WorkstationSource("map", "song", project)) };
            var messenger = new WeakReferenceMessenger();
            var owner = new WorkstationPageVM(source, new MarkerPlaybackCoordinator(new StubWorkstationAudioService(), Task.Delay),
                new ImmediateUiScheduler(), new SampleFileService(folder.FullName), new StubSampleFileDialogService(sourcePath),
                projects, messenger: messenger);
            try
            {
                await owner.LoadAsync(projectPath, default);
                owner.AcknowledgePresentationReady(owner.LoadGeneration);
                Assert.That(await owner.ImportSamplesAsync(), Is.EqualTo(new[] { "hit.wav" }));
                var imported = Path.Combine(folder.FullName, "Samples", "hit.wav");
                Assert.That(await File.ReadAllBytesAsync(imported), Is.EqualTo(new byte[] { 3, 7, 11 }));
                File.Delete(sourcePath);
                var mutation = messenger.Send(new ProjectSampleEditRequestedMessage(owner.SampleManagementContext!, default)
                    { FileName = "hit.wav", RenameTo = "renamed" });
                Assert.That(await mutation.Response, Is.True);
                Assert.That(track.SelectedSampleFileName, Is.EqualTo("renamed.wav"));
                await owner.UndoCommand.ExecuteAsync(null);
                Assert.That(track.SelectedSampleFileName, Is.EqualTo("hit.wav"));
                Assert.That(File.Exists(imported), Is.True);
                await owner.UndoCommand.ExecuteAsync(null);
                Assert.That(File.Exists(imported), Is.False);
                await owner.RedoCommand.ExecuteAsync(null);
                Assert.That(await File.ReadAllBytesAsync(imported), Is.EqualTo(new byte[] { 3, 7, 11 }));
                await owner.RedoCommand.ExecuteAsync(null);
                Assert.That(track.SelectedSampleFileName, Is.EqualTo("renamed.wav"));
                Assert.That(File.Exists(imported), Is.False);
                var saved = ProjectDataSerializer.Deserialize(await File.ReadAllTextAsync(projectPath));
                Assert.That(saved.Tracks.Single().SelectedSampleFileName, Is.EqualTo("renamed.wav"));
            }
            finally { await owner.DeactivateAsync(); }
        }
        finally { folder.Delete(true); }
    }
}
