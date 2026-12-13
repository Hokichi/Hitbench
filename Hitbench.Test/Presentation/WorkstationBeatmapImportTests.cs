using CommunityToolkit.Mvvm.Messaging;
using Hitbench.Core.Entities;
using Hitbench.Resources.DataModels;
using Hitbench.Services;
using Hitbench.Services.FileSystem;
using Hitbench.Services.ProjectFiles;
using Hitbench.Test.Services;
using Hitbench.ViewModels.Shell;

namespace Hitbench.Test.Presentation;

public sealed class WorkstationBeatmapImportTests
{
    [TestCase(true)]
    [TestCase(false)]
    [TestCase(null)]
    public async Task WarningIsProjectScoped(bool? neverShowAgain)
    {
        using var fixture = new OHsBeatmapImportFixture();
        var project = Project();
        var path = await SaveAsync(fixture, project);
        var dialogs = new StubOHsBeatmapImportDialogService { Warning = _ => Task.FromResult(neverShowAgain) };
        var vm = Create(fixture, dialogs, (_, _) => Task.FromResult(new WorkstationSource("map", "song", project)));
        try
        {
            await ReadyAsync(vm, path);
            await vm.ImportBeatmapCommand.ExecuteAsync(null);
            Assert.That(dialogs.Calls, Is.EqualTo(neverShowAgain is null ? new[] { "warning" } : new[] { "warning", "pick" }));
            Assert.That((await ReloadAsync(path)).ShowOsuImportWarning, Is.EqualTo(neverShowAgain != true));
            dialogs.Calls.Clear();
            await vm.ImportBeatmapCommand.ExecuteAsync(null);
            if (neverShowAgain == true) Assert.That(dialogs.Calls, Is.EqualTo(new[] { "pick" }));
            else Assert.That(dialogs.Calls.First(), Is.EqualTo("warning"));
            Assert.That(project.Tracks, Is.Empty);
        }
        finally { await vm.DeactivateAsync(); }
    }

    [Test]
    public async Task LateSelectionIsIgnoredAndDoubleInvocationIsRejected()
    {
        using var fixture = new OHsBeatmapImportFixture();
        fixture.Audio("mix.wav");
        var map = fixture.Write("", "0,0,1003,1,0,0:0:0:0:mix.wav");
        var original = Project(showWarning: false);
        var next = Project();
        var path = await SaveAsync(fixture, original);
        var nextPath = await SaveAsync(fixture, next, "next.json");
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var selection = new TaskCompletionSource<IReadOnlyList<OHsBeatmapImportTrack>?>(TaskCreationOptions.RunContinuationsAsynchronously);
        IReadOnlyList<OHsBeatmapImportTrack> offered = [];
        var dialogs = new StubOHsBeatmapImportDialogService
        {
            Pick = _ => Task.FromResult<string?>(map),
            Select = (tracks, token) => { offered = tracks; started.SetResult(token); return selection.Task; }
        };
        var vm = Create(fixture, dialogs, (name, _) => Task.FromResult(new WorkstationSource("map", "song", name == path ? original : next)));
        try
        {
            await ReadyAsync(vm, path);
            var import = vm.ImportBeatmapCommand.ExecuteAsync(null);
            var token = await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.That(vm.CanImportBeatmap, Is.False);
            Assert.That(vm.ImportBeatmapCommand.CanExecute(null), Is.False);
            await vm.ImportBeatmapCommand.ExecuteAsync(null);
            Assert.That(dialogs.Calls, Is.EqualTo(new[] { "pick", "select" }));
            var load = vm.LoadAsync(nextPath, default);
            Assert.That(token.IsCancellationRequested, Is.True);
            selection.SetResult(offered);
            await import;
            await load;
            Assert.That(original.Tracks, Is.Empty);
            Assert.That(next.Tracks, Is.Empty);
            Assert.That((await ReloadAsync(path)).Tracks, Is.Empty);
            Assert.That(Directory.Exists(Path.Combine(fixture.DirectoryPath, "Samples", "Mapset")), Is.False);
        }
        finally { selection.TrySetResult(null); await vm.DeactivateAsync(); }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task FailedSaveRollsBack(bool preference)
    {
        using var fixture = new OHsBeatmapImportFixture();
        fixture.Audio("mix.wav");
        var map = fixture.Write("", "0,0,1003,1,0,0:0:0:0:mix.wav");
        var originalTrack = new Track { Name = "Existing" };
        var project = Project(showWarning: preference);
        project.Tracks.Add(originalTrack);
        var path = await SaveAsync(fixture, project);
        var dialogs = new StubOHsBeatmapImportDialogService { Pick = _ => Task.FromResult<string?>(map), Warning = _ => Task.FromResult<bool?>(true) };
        var vm = Create(fixture, dialogs, (_, _) => Task.FromResult(new WorkstationSource("map", "song", project)),
            new FailOnceProjectFileService());
        try
        {
            await ReadyAsync(vm, path);
            vm.SelectedTrack = originalTrack;
            await vm.ImportBeatmapCommand.ExecuteAsync(null);
            Assert.That(project.Tracks, Is.EqualTo(new[] { originalTrack }));
            Assert.That(vm.SelectedTrack, Is.SameAs(originalTrack));
            Assert.That(project.ShowOsuImportWarning, Is.EqualTo(preference));
            Assert.That((await ReloadAsync(path)).Tracks.Single().Name, Is.EqualTo("Existing"));
            Assert.That(Directory.Exists(Path.Combine(fixture.DirectoryPath, "Samples", "Mapset")), Is.False);
            Assert.That(vm.ErrorMessage, Is.Not.Null);
            Assert.That(vm.CanImportBeatmap, Is.True);
            if (preference)
            {
                Assert.That(dialogs.Calls, Is.EqualTo(new[] { "warning" }));
                Assert.That(vm.SaveError, Is.Not.Null);
                vm.RetrySaveCommand.Execute(null);
                await vm.FlushSavesAsync();
            }
        }
        finally { await vm.DeactivateAsync(); }
    }

    [TestCase("warning")]
    [TestCase("pick")]
    [TestCase("read")]
    public async Task DeactivationRejectsLateResults(string stage)
    {
        using var fixture = new OHsBeatmapImportFixture();
        var project = Project(showWarning: stage == "warning");
        var path = await SaveAsync(fixture, project);
        var map = fixture.Write("", "");
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task<T> DelayAsync<T>(T value, CancellationToken token)
        {
            started.SetResult(token);
            await release.Task;
            return value;
        }

        var dialogs = new StubOHsBeatmapImportDialogService
        {
            Warning = token => DelayAsync<bool?>(true, token),
            Pick = token => stage == "pick" ? DelayAsync<string?>(map, token) : Task.FromResult<string?>(map)
        };
        var reader = new StubOHsBeatmapImportReader((_, token) => DelayAsync<IReadOnlyList<OHsBeatmapImportTrack>>([], token));
        var vm = Create(fixture, dialogs, (_, _) => Task.FromResult(new WorkstationSource("map", "song", project)), reader: reader);
        try
        {
            await ReadyAsync(vm, path);
            var import = vm.ImportBeatmapCommand.ExecuteAsync(null);
            var token = await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var closing = vm.DeactivateAsync();
            Assert.That(token.IsCancellationRequested, Is.True);
            release.SetResult();
            await import;
            await closing;
            Assert.That(dialogs.Calls, Is.EqualTo(new[] { stage == "warning" ? "warning" : "pick" }));
            var saved = await ReloadAsync(path);
            Assert.That(saved.ShowOsuImportWarning, Is.EqualTo(stage == "warning"));
            Assert.That(saved.Tracks, Is.Empty);
        }
        finally { release.TrySetResult(); await vm.DeactivateAsync(); }
    }

    [Test]
    public async Task ReservedInstrumentFolderDisablesImport()
    {
        using var fixture = new OHsBeatmapImportFixture();
        var project = Project();
        project.Tracks.Add(new InstrumentalTrack { Name = "Keys", FolderName = "mapset" });
        var path = await SaveAsync(fixture, project);
        var dialogs = new StubOHsBeatmapImportDialogService();
        var vm = Create(fixture, dialogs, (_, _) => Task.FromResult(new WorkstationSource("map", "song", project)));
        try
        {
            await ReadyAsync(vm, path);
            Assert.That(vm.ImportBeatmapCommand.CanExecute(null), Is.False);
            await vm.ImportBeatmapCommand.ExecuteAsync(null);
            Assert.That(dialogs.Calls, Is.Empty);
        }
        finally { await vm.DeactivateAsync(); }
    }

    internal static ProjectData Project(bool showWarning = true) =>
        new() { ShowOsuImportWarning = showWarning, UninheritedPoints = TimingTestData.Points([0], [120]), ControlPoints = [new()] };

    internal static async Task<string> SaveAsync(OHsBeatmapImportFixture fixture, ProjectData project, string name = "project.json")
    {
        var path = Path.Combine(fixture.DirectoryPath, name);
        await new ProjectFileService(fixture.DirectoryPath).SaveAsync(path, ProjectDataSerializer.Serialize(project), default);
        return path;
    }

    internal static async Task<ProjectData> ReloadAsync(string path) =>
        ProjectDataSerializer.Deserialize(await File.ReadAllTextAsync(path));

    internal static WorkstationPageVM Create(OHsBeatmapImportFixture fixture, StubOHsBeatmapImportDialogService dialogs,
        Func<string, CancellationToken, Task<WorkstationSource>> load, IProjectFileService? files = null,
        StubWorkstationAudioService? audio = null, IOHsBeatmapImportReader? reader = null) =>
        new(new StubWorkstationSourceService { Load = load },
            new MarkerPlaybackCoordinator(audio ?? new StubWorkstationAudioService(), Task.Delay), new ImmediateUiScheduler(),
            new SampleFileService(fixture.DirectoryPath), projectFiles: files ?? new ProjectFileService(fixture.DirectoryPath),
            messenger: new WeakReferenceMessenger(), beatmapReader: reader ?? new OHsBeatmapImportReader(), beatmapDialogs: dialogs);

    internal static async Task ReadyAsync(WorkstationPageVM vm, string path)
    {
        await vm.LoadAsync(path, default);
        vm.AcknowledgePresentationReady(vm.LoadGeneration);
    }
}
