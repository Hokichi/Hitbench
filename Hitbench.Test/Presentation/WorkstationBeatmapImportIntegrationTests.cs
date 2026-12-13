using Hitbench.Core.Entities;
using Hitbench.Core.Enums;
using Hitbench.Resources.DataModels;
using Hitbench.Services;
using Hitbench.Services.ProjectFiles;
using Hitbench.Test.Services;
using static Hitbench.Test.Presentation.WorkstationBeatmapImportTests;

namespace Hitbench.Test.Presentation;

public sealed class WorkstationBeatmapImportIntegrationTests
{
    [Test]
    public async Task ExportThenImportSelectedBank()
    {
        using var fixture = new OHsBeatmapImportFixture();
        var map = fixture.Write("0,500,4,1,0,100,1,0", "");
        var source = OHsExportBeatmap.Parse(await File.ReadAllTextAsync(map));
        OHsExportVoice[] voices = [
            new(1003, "mix.wav", 100, "Soft", SampleType.Clap, 0),
            new(1217, "mix.wav", 100, "Soft", SampleType.Clap, 0),
            new(1400, "other.wav", 100, "Drum", SampleType.Finish, 1)
        ];
        var input = new OHsExportInput(new("Imported", 5, ".wav", ".wav", false), source, voices, source.TimingPoints);
        var export = OHsExportPlanner.Plan(input, default);
        await File.WriteAllTextAsync(map, OHsExportBeatmapWriter.Write(input, export));
        var chosen = "";
        foreach (var (index, bank) in export.Banks)
        {
            foreach (var (slot, asset) in bank.Where(pair => !pair.Value.IsNativeFallback))
            {
                var name = OHsExportRepresentations.FileName(slot, index, ".wav");
                fixture.Audio(name, 9);
                if (asset.Sources.Any(s => s.FileName == "mix.wav")) chosen = name;
            }
        }
        Assert.That(chosen, Is.Not.Empty);
        fixture.Audio("soft-hitclap300.wav");
        var project = Project(showWarning: false);
        project.BeatmapPath = "original-mapset";
        project.Tracks.Add(new Track { Name = "Existing" });
        var path = await SaveAsync(fixture, project);
        var dialogs = new StubOHsBeatmapImportDialogService
        {
            Pick = _ => Task.FromResult<string?>(map),
            Select = (tracks, _) =>
            {
                Assert.That(tracks, Has.Count.EqualTo(2));
                Assert.That(tracks.Any(track => track.RelativePath == "soft-hitclap300.wav"), Is.False);
                return Task.FromResult<IReadOnlyList<OHsBeatmapImportTrack>?>([tracks.Single(track => track.RelativePath == chosen)]);
            }
        };
        var vm = Create(fixture, dialogs, (_, _) => Task.FromResult(new WorkstationSource("map", "song", project)));
        try
        {
            await ReadyAsync(vm, path);
            await vm.ImportBeatmapCommand.ExecuteAsync(null);
            Assert.That(vm.ErrorMessage, Is.Null);
            var saved = await ReloadAsync(path);
            Assert.That(saved.Tracks, Has.Count.EqualTo(2));
            Assert.That(saved.Tracks.Last().Samples.Select(sample => sample.Timestamp), Is.EqualTo(new[] { 1003, 1217 }));
            Assert.That(saved.BeatmapPath, Is.EqualTo("original-mapset"));
            Assert.That(saved.UninheritedPoints.Single().BPM, Is.EqualTo(120));
            var directory = Path.Combine(fixture.DirectoryPath, "Samples", "Mapset");
            Assert.That(Directory.GetFiles(directory).Select(Path.GetFileName), Is.EqualTo(new[] { chosen }));
            await vm.UndoCommand.ExecuteAsync(null);
            Assert.That(project.Tracks.Single().Name, Is.EqualTo("Existing"));
            Assert.That(Directory.Exists(directory), Is.False);
            await vm.RedoCommand.ExecuteAsync(null);
            Assert.That(project.Tracks.Last().Samples.Select(sample => sample.Timestamp), Is.EqualTo(new[] { 1003, 1217 }));
            Assert.That(Directory.GetFiles(directory).Select(Path.GetFileName), Is.EqualTo(new[] { chosen }));
        }
        finally { await vm.DeactivateAsync(); }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task FileAndTrackCommitReplayTogether(bool reused)
    {
        using var fixture = new OHsBeatmapImportFixture();
        fixture.Audio("mix.wav", 7);
        var map = fixture.Write("", "0,0,1003,1,0,0:0:0:0:mix.wav\n0,0,1217,1,0,0:0:0:0:mix.wav");
        var imported = Path.Combine(fixture.DirectoryPath, "Samples", "Mapset", "mix.wav");
        if (reused) fixture.Audio("Samples/Mapset/mix.wav", 7);
        var project = Project(showWarning: false);
        var path = await SaveAsync(fixture, project);
        var dialogs = new StubOHsBeatmapImportDialogService { Pick = _ => Task.FromResult<string?>(map) };
        var audio = new StubWorkstationAudioService();
        var vm = Create(fixture, dialogs, (_, _) => Task.FromResult(new WorkstationSource("map", "song", project)), audio: audio);
        try
        {
            await ReadyAsync(vm, path);
            await vm.ImportBeatmapCommand.ExecuteAsync(null);
            await vm.FlushPlaybackUpdatesAsync();
            Assert.That(vm.ErrorMessage, Is.Null);
            Assert.That(vm.SelectedTrack, Is.SameAs(project.Tracks.Single()));
            Assert.That((await ReloadAsync(path)).Tracks.Single().Samples.Select(sample => sample.Timestamp), Is.EqualTo(new[] { 1003, 1217 }));
            Assert.That(await File.ReadAllBytesAsync(imported), Is.EqualTo(new byte[] { 7 }));
            Assert.That(audio.SampleUpdates.Last().Select(sample => sample.Timestamp), Is.EqualTo(new[] { 1003, 1217 }));
            bool? lastContentEnabled = null;
            bool? lastInteractionReady = null;
            vm.PropertyChanged += (_, change) =>
            {
                if (change.PropertyName == nameof(vm.IsWorkstationContentEnabled))
                    lastContentEnabled = vm.IsWorkstationContentEnabled;
                if (change.PropertyName == nameof(vm.IsInteractionReady))
                    lastInteractionReady = vm.IsInteractionReady;
            };
            await vm.UndoCommand.ExecuteAsync(null);
            Assert.That(lastContentEnabled, Is.True);
            Assert.That(lastInteractionReady, Is.True);
            Assert.That(vm.CanPlay, Is.True);
            Assert.That(vm.CanImportBeatmap, Is.True);
            Assert.That(vm.RedoCommand.CanExecute(null), Is.True);
            Assert.That(project.Tracks, Is.Empty);
            Assert.That(File.Exists(imported), Is.EqualTo(reused));
            Assert.That((await ReloadAsync(path)).Tracks, Is.Empty);
            lastContentEnabled = lastInteractionReady = null;
            await vm.RedoCommand.ExecuteAsync(null);
            Assert.That(lastContentEnabled, Is.True);
            Assert.That(lastInteractionReady, Is.True);
            Assert.That(vm.CanPlay, Is.True);
            Assert.That(vm.CanImportBeatmap, Is.True);
            Assert.That(vm.UndoCommand.CanExecute(null), Is.True);
            Assert.That(project.Tracks, Has.Count.EqualTo(1));
            Assert.That(File.Exists(imported), Is.True);
            Assert.That((await ReloadAsync(path)).ShowOsuImportWarning, Is.False);
        }
        finally { await vm.DeactivateAsync(); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task UndoPublishesReadinessAfterSaveCompletes(bool failSave)
    {
        using var fixture = new OHsBeatmapImportFixture();
        fixture.Audio("mix.wav");
        var map = fixture.Write("", "0,0,1003,1,0,0:0:0:0:mix.wav");
        var imported = Path.Combine(fixture.DirectoryPath, "Samples", "Mapset", "mix.wav");
        var project = Project(showWarning: false);
        var path = await SaveAsync(fixture, project);
        var dialogs = new StubOHsBeatmapImportDialogService { Pick = _ => Task.FromResult<string?>(map) };
        var fileService = new ProjectFileService(fixture.DirectoryPath);
        var saves = new StubProjectFileService((_, _, _) => throw new NotSupportedException()) { Save = fileService.SaveAsync };
        var vm = Create(fixture, dialogs, (_, _) => Task.FromResult(new WorkstationSource("map", "song", project)), files: saves);
        var enteredSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await ReadyAsync(vm, path);
            await vm.ImportBeatmapCommand.ExecuteAsync(null);
            Assert.That(vm.ErrorMessage, Is.Null);
            bool? lastContentEnabled = null;
            vm.PropertyChanged += (_, change) =>
            {
                if (change.PropertyName == nameof(vm.IsWorkstationContentEnabled))
                    lastContentEnabled = vm.IsWorkstationContentEnabled;
            };
            saves.Save = async (savePath, json, token) =>
            {
                enteredSave.TrySetResult();
                await releaseSave.Task;
                if (failSave) throw new IOException("Save failed during undo.");
                await fileService.SaveAsync(savePath, json, token);
            };

            var undo = vm.UndoCommand.ExecuteAsync(null);
            await enteredSave.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.That(vm.CanEditTracks, Is.False);
            Assert.That(lastContentEnabled, Is.False);
            Assert.That(vm.PlayPauseCommand.CanExecute(null), Is.False);
            releaseSave.SetResult();
            await undo;

            Assert.That(lastContentEnabled, Is.True);
            Assert.That(vm.PlayPauseCommand.CanExecute(null), Is.True);
            Assert.That(vm.ImportBeatmapCommand.CanExecute(null), Is.True);
            Assert.That(project.Tracks, Has.Count.EqualTo(failSave ? 1 : 0));
            Assert.That((await ReloadAsync(path)).Tracks, Has.Count.EqualTo(failSave ? 1 : 0));
            Assert.That(File.Exists(imported), Is.EqualTo(failSave));
            if (failSave)
            {
                Assert.That(vm.ErrorMessage, Does.Contain("Save failed during undo."));
                Assert.That(vm.UndoCommand.CanExecute(null), Is.True);
            }
            else Assert.That(vm.RedoCommand.CanExecute(null), Is.True);
        }
        finally
        {
            releaseSave.TrySetResult();
            await vm.DeactivateAsync();
        }
    }

    [Test]
    public async Task UndoRestoresReadinessWhenSampleChanged()
    {
        using var fixture = new OHsBeatmapImportFixture();
        fixture.Audio("mix.wav");
        var map = fixture.Write("", "0,0,1003,1,0,0:0:0:0:mix.wav");
        var imported = Path.Combine(fixture.DirectoryPath, "Samples", "Mapset", "mix.wav");
        var project = Project(showWarning: false);
        var path = await SaveAsync(fixture, project);
        var dialogs = new StubOHsBeatmapImportDialogService { Pick = _ => Task.FromResult<string?>(map) };
        var vm = Create(fixture, dialogs, (_, _) => Task.FromResult(new WorkstationSource("map", "song", project)));
        try
        {
            await ReadyAsync(vm, path);
            await vm.ImportBeatmapCommand.ExecuteAsync(null);
            await File.WriteAllBytesAsync(imported, [9]);
            bool? lastContentEnabled = null;
            vm.PropertyChanged += (_, change) =>
            {
                if (change.PropertyName == nameof(vm.IsWorkstationContentEnabled))
                    lastContentEnabled = vm.IsWorkstationContentEnabled;
            };

            await vm.UndoCommand.ExecuteAsync(null);

            Assert.That(lastContentEnabled, Is.True);
            Assert.That(vm.ErrorMessage, Does.Contain("Sample changed outside the project edit"));
            Assert.That(vm.UndoCommand.CanExecute(null), Is.True);
            Assert.That(project.Tracks, Has.Count.EqualTo(1));
            Assert.That((await ReloadAsync(path)).Tracks, Has.Count.EqualTo(1));
            Assert.That(await File.ReadAllBytesAsync(imported), Is.EqualTo(new byte[] { 9 }));
        }
        finally { await vm.DeactivateAsync(); }
    }
}
