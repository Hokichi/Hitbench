using CommunityToolkit.Mvvm.Messaging;
using Hitbench.Resources.DataModels;
using Hitbench.ViewModels.Popups;

namespace Hitbench.Test.Presentation;

public class KeysMappingSelectionTests
{
    [Test]
    public async Task SelectionDoesNotDisableDrawerWhileStoppingPreview()
    {
        var context = new InstrumentalTrackContext("project.json", null, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var pending = new TaskCompletionSource();
        var preview = new StubSamplePreviewService { Stop = () => pending.Task };
        var vm = new KeysMappingDrawerVM(new(context, "Piano", 100, new Dictionary<string, string>(), [], [], 0), new WeakReferenceMessenger(), new ImmediateUiScheduler(), new StubSampleFileService([]), new StubSampleFileDialogService((string?)null), preview: preview);
        var selection = vm.SelectKeyAsync("C5");
        try { Assert.That(vm.CanEditMapping, Is.True); }
        finally { pending.SetResult(); await selection; await vm.DeactivateAsync(); }
    }

    [Test]
    public async Task SelectionStartsEmptyAndInvalidDraftKeepsOriginalKey()
    {
        var context = new InstrumentalTrackContext("project.json", null, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var vm = new KeysMappingDrawerVM(new(context, "Piano", 100, new Dictionary<string, string>(), [], [], 0), new WeakReferenceMessenger(), new ImmediateUiScheduler(), new StubSampleFileService([]), new StubSampleFileDialogService((string?)null));
        try
        {
            Assert.That(vm.SelectedEntry, Is.Null);
            Assert.That(await vm.SelectKeyAsync("C5"), Is.True);
            vm.SelectedEntry!.DraftFileName = "../bad.wav";
            Assert.That(await vm.SelectKeyAsync("D5"), Is.False);
            Assert.That(vm.SelectedEntry.Key, Is.EqualTo("C5"));
        }
        finally { await vm.DeactivateAsync(); }
    }
}