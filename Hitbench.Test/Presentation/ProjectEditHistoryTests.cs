using CommunityToolkit.Mvvm.Messaging;
using Hitbench.Core.Entities;
using Hitbench.Resources.DataModels;
using Hitbench.Resources.Messages;
using Hitbench.Services;
using Hitbench.ViewModels.Shell;

namespace Hitbench.Test.Presentation;

public class ProjectEditHistoryTests
{
    [Test]
    public async Task BothSurfacesReplayOneSequence()
    {
        var sampleTrack = new Track { SelectedSampleFileName = "hit.wav" };
        var pianoTrack = new InstrumentalTrack { KeyFiles = new() { ["C4"] = "hit.wav" } };
        var project = new ProjectData
        {
            Tracks = [sampleTrack, pianoTrack],
            UninheritedPoints = TimingTestData.Points([0], [120])
        };
        var messenger = new WeakReferenceMessenger();
        var dialog = new StubInstrumentalTrackDialogService();
        var source = new StubWorkstationSourceService
        {
            Load = (_, _) => Task.FromResult(new WorkstationSource("map", "song", project))
        };
        var owner = new WorkstationPageVM(source,
            new MarkerPlaybackCoordinator(new StubWorkstationAudioService(), Task.Delay), new ImmediateUiScheduler(),
            sampleFiles: new StubSampleFileService(["hit.wav"]), messenger: messenger, instrumentDialogs: dialog);
        InstrumentalTrackSnapshot? snapshot = null;
        messenger.Register<InstrumentalTrackChangedMessage>(this, (_, message) => snapshot = message.Snapshot);
        dialog.Arrangement = (data, _) =>
        {
            var context = data.Track.Context;
            var originalSample = sampleTrack.Samples.Single();
            messenger.Send(new PlaceInstrumentalNoteRequestedMessage(context, Guid.NewGuid(), "C4", 250, 4));
            var originalNote = snapshot!.Notes.Single();

            owner.UndoCommand.Execute(null);
            Assert.That(sampleTrack.Samples, Is.EqualTo(new[] { originalSample }));
            Assert.That(pianoTrack.Notes, Is.Empty);
            messenger.Send(new ReplayInstrumentalNoteHistoryRequestedMessage(context, Guid.NewGuid(), false));
            Assert.That(sampleTrack.Samples, Is.Empty);

            owner.RedoCommand.Execute(null);
            messenger.Send(new ReplayInstrumentalNoteHistoryRequestedMessage(context, Guid.NewGuid(), true));
            Assert.That(sampleTrack.Samples, Is.EqualTo(new[] { originalSample }));
            Assert.That(snapshot!.Notes.Single(), Is.EqualTo(originalNote));
            return Task.CompletedTask;
        };

        try
        {
            await owner.LoadAsync("project.json", default);
            owner.AcknowledgePresentationReady(owner.LoadGeneration);
            owner.IsAdditionMode = true;
            Assert.That(owner.PlaceSample(sampleTrack, 125), Is.True);
            await owner.ViewArrangementCommand.ExecuteAsync(pianoTrack);
            Assert.That(owner.ErrorMessage, Is.Null);
        }
        finally
        {
            await owner.DeactivateAsync();
            messenger.UnregisterAll(this);
        }
    }
}
