using CommunityToolkit.Mvvm.Messaging;
using Hitbench.Resources.DataModels;
using Hitbench.ViewModels.Popups;

namespace Hitbench.Test.Presentation;

public class InstrumentalArrangementPreviewTests
{
    [Test]
    public async Task SupersededPreviewCannotReplaceNewerKey()
    {
        var context = new InstrumentalTrackContext(Path.Combine(Path.GetTempPath(), "project.json"), null, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var snapshot = new InstrumentalTrackSnapshot(context, "Piano", 100, new Dictionary<string, string> { ["A4"] = "Piano/A4.wav", ["B4"] = "Piano/B4.wav" }, [], null, 0);
        var pending = new TaskCompletionSource();
        var preview = new StubSamplePreviewService { Play = _ => pending.Task, IgnorePlayCancellation = true };
        var vm = new InstrumentalArrangementDrawerVM(InstrumentalArrangementTestContext.Create(snapshot, [0], [120], TimeSpan.Zero, 4, 32), new WeakReferenceMessenger(), new ImmediateUiScheduler(), preview);
        var first = vm.PreviewKeyAsync("A4", default);
        var second = vm.PreviewKeyAsync("B4", default);
        pending.SetResult(); await first; await second;
        Assert.That(preview.PlayedPaths.Last(), Does.EndWith("B4.wav"));
        await vm.DeactivateAsync(); await vm.DeactivateAsync();
        Assert.That(preview.DisposeCalls, Is.EqualTo(1));
    }

    [TestCase(true, true, 1)]
    [TestCase(true, false, 0)]
    [TestCase(false, true, 0)]
    public async Task OnlySuccessfulEditsAutoPlay(bool enabled, bool changed, int expected)
    {
        var context = new InstrumentalTrackContext(Path.Combine(Path.GetTempPath(), "project.json"), null, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var snapshot = new InstrumentalTrackSnapshot(context, "Piano", 100, new Dictionary<string, string> { ["A4"] = "Piano/A4.wav" }, [], ["Piano/A4.wav"], 0);
        var timeline = new OHsInstrumentalTimelineSnapshot(context, 0, TimeSpan.FromSeconds(10), TimeSpan.Zero, false, true, true, Hitbench.Test.TimingTestData.Points([0], [120]), 32, 3, true, null, true, enabled);
        var messenger = new WeakReferenceMessenger();
        var preview = new StubSamplePreviewService();
        var vm = new InstrumentalArrangementDrawerVM(new(snapshot, timeline), messenger, new ImmediateUiScheduler(), preview);
        var recipient = new object();
        messenger.Register<Hitbench.Resources.Messages.PlaceInstrumentalNoteRequestedMessage>(recipient, (_, m) => messenger.Send(new Hitbench.Resources.Messages.InstrumentalEditResultMessage(context, m.RequestId, changed, null, null)));
        await vm.InitializeAsync(default);
        vm.PlaceNote("A4", 1000);
        await vm.PreviewCompletion;
        Assert.That(preview.PlayedPaths.Count, Is.EqualTo(expected));
        await vm.DeactivateAsync();
    }

    [Test]
    public async Task KeyAuditionWorksWithAutoPlayOffAndStopsOnDeactivation()
    {
        var context = new InstrumentalTrackContext(Path.Combine(Path.GetTempPath(), "project.json"), null, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var snapshot = new InstrumentalTrackSnapshot(context, "Piano", 100, new Dictionary<string, string> { ["A4"] = "Piano/A4.wav" }, [], ["Piano/A4.wav"], 0);
        var preview = new StubSamplePreviewService();
        var vm = new InstrumentalArrangementDrawerVM(InstrumentalArrangementTestContext.Create(snapshot, [0], [120], TimeSpan.Zero, 4, 32), new WeakReferenceMessenger(), new ImmediateUiScheduler(), preview);
        await vm.PreviewKeyAsync("A4", default);
        await vm.PreviewKeyAsync("C4", default);
        Assert.That(preview.PlayedPaths, Has.Count.EqualTo(1));
        await vm.DeactivateAsync();
        Assert.That(preview.Disposed, Is.True);
        Assert.That(preview.Playing, Is.False);
    }
}