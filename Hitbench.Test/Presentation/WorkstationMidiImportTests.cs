using Hitbench.Core.Entities;
using Hitbench.Resources.DataModels;
using Hitbench.Resources.Messages;
using Hitbench.Services;
using Hitbench.Test.Services;
using Hitbench.ViewModels.Shell;

namespace Hitbench.Test.Presentation;

public class WorkstationMidiImportTests
{
    [TestCase(false, OHsMidiImportMode.ProjectBpm, 1333)]
    [TestCase(true, OHsMidiImportMode.AsIs, 2000)]
    [TestCase(true, OHsMidiImportMode.ClosestBeat, 2000)]
    [TestCase(true, OHsMidiImportMode.ProjectBpm, 1333)]
    public async Task SelectedTimingModeControlsAtomicImport(bool explicitTempo, OHsMidiImportMode mode, int expected)
    {
        var reader = new StubOHsMidiFileReader { Read = (_, _) => Task.FromResult(OHsMidiImportMapperTests.Source(explicitTempo: explicitTempo)) };
        var dialogs = new StubOHsMidiImportDialogService { Mode = mode };
        var (vm, saves, project, _) = Create(reader, dialogs);
        try
        {
            await Ready(vm);
            await vm.ImportMidiCommand.ExecuteAsync(null); await vm.FlushSavesAsync();
            Assert.That(((InstrumentalTrack)project.Tracks.Single()).Notes.Single().Timestamp, Is.EqualTo(expected));
            Assert.That(dialogs.WizardCalls, Is.EqualTo(1));
            Assert.That(dialogs.DefaultMode, Is.EqualTo(explicitTempo ? OHsMidiImportMode.AsIs : OHsMidiImportMode.ProjectBpm));
            Assert.That(saves.Writes, Is.EqualTo(1));
            Assert.That(vm.SelectedTrack, Is.SameAs(project.Tracks[0]));
            Assert.That(vm.CanImportMidi, Is.True);
        }
        finally { await vm.DeactivateAsync(); }
    }

    [Test]
    public async Task MatchingTempoOpensWizardAndDefaultsToExpressiveTiming()
    {
        var reader = new StubOHsMidiFileReader { Read = (_, _) => Task.FromResult(OHsMidiImportMapperTests.Source(123)) };
        var dialogs = new StubOHsMidiImportDialogService();
        var (vm, saves, project, _) = Create(reader, dialogs, bpm: 120);
        try
        {
            await Ready(vm); await vm.ImportMidiCommand.ExecuteAsync(null);
            Assert.That(dialogs.WizardCalls, Is.EqualTo(1));
            Assert.That(((InstrumentalTrack)project.Tracks.Single()).Notes.Single().Timestamp, Is.EqualTo(128));
        }
        finally { await vm.DeactivateAsync(); }
    }

    [Test]
    public async Task MidiImportKeepsDefaultColorsWithoutAppearancePrompts()
    {
        var source = new OHsMidiImportSource("song.mid", 480, false, [new(0, 500000, 0)],
            [new(1, 1, "Piano", [new(60, 0, 0)]), new(2, 1, null, [new(64, 0, 0)])], 0, []);
        var reader = new StubOHsMidiFileReader { Read = (_, _) => Task.FromResult(source) };
        var appearanceCalls = 0;
        var appearance = new StubOHsTrackAppearanceDialogService
        {
            Request = (_, _) =>
            {
                appearanceCalls++;
                return Task.FromResult<OHsTrackAppearanceResult?>(null);
            }
        };
        var (vm, saves, project, _) = Create(reader, new(), appearance: appearance);
        try
        {
            await Ready(vm);
            await vm.ImportMidiCommand.ExecuteAsync(null);
            await vm.FlushSavesAsync();

            Assert.That(project.Tracks.Select(track => (track.Name, track.Color)),
                Is.EqualTo(new[] { ("Piano", (string?)null), ("song_Track2", (string?)null) }));
            Assert.That(appearanceCalls, Is.Zero);
            Assert.That(saves.Writes, Is.EqualTo(1));
            Assert.That(vm.SelectedTrack, Is.SameAs(project.Tracks[0]));
        }
        finally { await vm.DeactivateAsync(); }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task CanceledPickerOrTimingChoiceDoesNotWrite(bool picker)
    {
        var dialogs = new StubOHsMidiImportDialogService { Path = picker ? null : "song.mid", CancelWizard = true };
        var (vm, saves, project, errors) = Create(new(), dialogs);
        try
        {
            await Ready(vm);
            await vm.ImportMidiCommand.ExecuteAsync(null);
            Assert.That(dialogs.WizardCalls, Is.EqualTo(picker ? 0 : 1));
            Assert.That(project.Tracks, Is.Empty);
            Assert.That(saves.Writes, Is.Zero);
            Assert.That(errors.Messages, Is.Empty);
        }
        finally { await vm.DeactivateAsync(); }
    }

    [Test]
    public async Task RejectedExclusionsAbortWholeBatch()
    {
        var source = OHsMidiImportMapperTests.Source();
        var reader = new StubOHsMidiFileReader
        {
            Read = (_, _) => Task.FromResult(new OHsMidiImportSource(source.FileName,
            480, true, source.Tempos, source.Parts, 1, [], source.Tracks.Select(track => track with { ExcludedPitchCount = 1 }).ToArray()))
        };
        var dialogs = new StubOHsMidiImportDialogService { CancelWizard = true };
        var (vm, saves, project, _) = Create(reader, dialogs);
        try { await Ready(vm); await vm.ImportMidiCommand.ExecuteAsync(null); Assert.That(dialogs.SawExclusions, Is.True); Assert.That(project.Tracks, Is.Empty); Assert.That(saves.Writes, Is.Zero); }
        finally { await vm.DeactivateAsync(); }
    }

    [TestCase(false, "Cannot import MIDI", "broken MIDI")]
    [TestCase(true, "Unsupported MIDI format", "unsupported MIDI")]
    public async Task ReaderFailureUsesMessageBoundaryAndRestoresGates(bool unsupported, string summary, string detail)
    {
        var reader = new StubOHsMidiFileReader
        {
            Read = (_, _) => throw (unsupported ? new NotSupportedException(detail) : new InvalidDataException(detail))
        };
        var dialogs = new StubOHsMidiImportDialogService();
        var (vm, saves, project, errors) = Create(reader, dialogs);
        try
        {
            await Ready(vm); await vm.ImportMidiCommand.ExecuteAsync(null);
            Assert.That(errors.Messages, Is.EqualTo(new[] { new OHsWorkstationErrorMessage(summary, detail) }));
            Assert.That(dialogs.WizardCalls, Is.Zero);
            Assert.That(project.Tracks, Is.Empty); Assert.That(saves.Writes, Is.Zero); Assert.That(vm.CanPlay, Is.True); Assert.That(vm.CanImportMidi, Is.True);
        }
        finally { await vm.DeactivateAsync(); }
    }

    [Test]
    public async Task TimingChangesWhileChoosingPreventStaleCommit()
    {
        var entered = new TaskCompletionSource(); var release = new TaskCompletionSource<OHsMidiImportMode?>();
        var dialogs = new StubOHsMidiImportDialogService { Choose = _ => { entered.SetResult(); return release.Task; } };
        var (vm, saves, project, errors) = Create(new(), dialogs);
        try
        {
            await Ready(vm); var import = vm.ImportMidiCommand.ExecuteAsync(null); await entered.Task;
            project.UninheritedPoints.Add(new() { Offset = 1000, BPM = 240 }); release.SetResult(OHsMidiImportMode.ProjectBpm);
            await import; Assert.That(project.Tracks, Is.Empty); Assert.That(saves.Writes, Is.Zero); Assert.That(errors.Messages, Is.Empty);
        }
        finally { release.TrySetResult(null); await vm.DeactivateAsync(); }
    }

    [Test]
    public async Task ChangedProjectTrackNameRejectsStaleReview()
    {
        var entered = new TaskCompletionSource();
        var release = new TaskCompletionSource<OHsMidiImportMode?>();
        var dialogs = new StubOHsMidiImportDialogService { Choose = _ => { entered.SetResult(); return release.Task; } };
        var (vm, saves, project, _) = Create(new(), dialogs);
        var existing = new Track { Name = "Existing" };
        project.Tracks.Add(existing);
        try
        {
            await Ready(vm);
            var operation = vm.ImportMidiCommand.ExecuteAsync(null);
            await entered.Task;
            existing.Name = "Renamed";
            release.SetResult(OHsMidiImportMode.AsIs);
            await operation;
            Assert.That(project.Tracks, Is.EqualTo(new[] { existing }));
            Assert.That(saves.Writes, Is.Zero);
        }
        finally { release.TrySetResult(null); await vm.DeactivateAsync(); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task NavigationCancelsUncooperativeReaderAndBlocksConcurrentEdits(bool deactivate)
    {
        var entered = new TaskCompletionSource(); var release = new TaskCompletionSource<OHsMidiImportSource>();
        var reader = new StubOHsMidiFileReader { Read = (_, _) => { entered.TrySetResult(); return release.Task; } };
        var dialogs = new StubOHsMidiImportDialogService();
        var (vm, saves, project, errors) = Create(reader, dialogs);
        try
        {
            await Ready(vm); var import = vm.ImportMidiCommand.ExecuteAsync(null); await entered.Task;
            Assert.That(vm.CanPlay, Is.False); Assert.That(vm.CanAddTrack, Is.False); Assert.That(vm.CanZoom, Is.False);
            await vm.ImportMidiCommand.ExecuteAsync(null); Assert.That(reader.Calls, Is.EqualTo(1));
            var navigation = deactivate ? vm.DeactivateAsync() : vm.LoadAsync("other.json", default);
            Assert.That(navigation.IsCompleted, Is.False);
            release.SetResult(OHsMidiImportMapperTests.Source()); await Task.WhenAll(import, navigation);
            Assert.That(project.Tracks, Is.Empty); Assert.That(saves.Writes, Is.Zero); Assert.That(errors.Messages, Is.Empty);
        }
        finally { release.TrySetResult(OHsMidiImportMapperTests.Source()); await vm.DeactivateAsync(); }
    }

    [Test]
    public async Task FlushSavesWaitsForOwnedImport()
    {
        var entered = new TaskCompletionSource(); var release = new TaskCompletionSource<OHsMidiImportSource>();
        var reader = new StubOHsMidiFileReader { Read = (_, _) => { entered.SetResult(); return release.Task; } };
        var (vm, saves, _, _) = Create(reader, new());
        try
        {
            await Ready(vm); var import = vm.ImportMidiCommand.ExecuteAsync(null); await entered.Task;
            var flush = vm.FlushSavesAsync();
            Assert.That(flush.IsCompleted, Is.False);
            release.SetResult(OHsMidiImportMapperTests.Source()); await Task.WhenAll(flush, import);
            Assert.That(saves.Writes, Is.EqualTo(1));
        }
        finally { release.TrySetResult(OHsMidiImportMapperTests.Source()); await vm.DeactivateAsync(); }
    }

    private static (WorkstationPageVM Vm, DelayedProjectFileService Saves, ProjectData Project, WorkstationErrorRecorder Errors) Create(
        StubOHsMidiFileReader reader, StubOHsMidiImportDialogService dialogs, int bpm = 180,
        StubOHsTrackAppearanceDialogService? appearance = null)
    {
        var project = new ProjectData { UninheritedPoints = TimingTestData.Points([0], [bpm]), ControlPoints = [new()] };
        var saves = new DelayedProjectFileService(); saves.Release();
        var errors = new WorkstationErrorRecorder();
        var vm = new WorkstationPageVM(new StubWorkstationSourceService { Load = (_, _) => Task.FromResult(new WorkstationSource("map", "song", project)) },
            new MarkerPlaybackCoordinator(new StubWorkstationAudioService(), Task.Delay), new ImmediateUiScheduler(), projectFiles: saves,
            saveDelay: (_, _) => Task.CompletedTask, midiReader: reader, midiDialogs: dialogs, trackAppearanceDialog: appearance,
            messenger: errors.Messenger);
        return (vm, saves, project, errors);
    }

    private static async Task Ready(WorkstationPageVM vm)
    {
        await vm.LoadAsync("project.json", default); vm.AcknowledgePresentationReady(vm.LoadGeneration);
    }
}
