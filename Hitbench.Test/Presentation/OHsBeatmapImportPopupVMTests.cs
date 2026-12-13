using Hitbench.Core.Enums;
using Hitbench.Resources.DataModels;
using Hitbench.ViewModels.Popups;

namespace Hitbench.Test.Presentation;

public sealed class OHsBeatmapImportPopupVMTests
{
    [Test]
    public void WarningAndEmptyListAreDistinct()
    {
        var warning = new OHsBeatmapImportPopupVM(null);
        var empty = new OHsBeatmapImportPopupVM([]);
        Assert.That(warning.IsWarning, Is.True);
        Assert.That(warning.NeverShowAgain, Is.False);
        Assert.That(warning.CanConfirm, Is.True);
        Assert.That(empty.IsWarning, Is.False);
        Assert.That(empty.CanConfirm, Is.False);
    }

    [Test]
    public void CheckedOnly()
    {
        OHsBeatmapImportTrack[] tracks = [new("a.wav", "", SampleType.Clap, "Soft", [1003]), new("b.wav", "", SampleType.Normal, "None", [1217])];
        var vm = new OHsBeatmapImportPopupVM(tracks);
        Assert.That(vm.Rows.All(row => row.IsChecked), Is.True);
        vm.Rows[0].IsChecked = false;
        Assert.That(vm.GetSelection(), Is.EqualTo(new[] { tracks[1] }));
        List<string?> changes = [];
        vm.PropertyChanged += (_, args) => changes.Add(args.PropertyName);
        vm.Rows[1].IsChecked = false;
        Assert.That(vm.CanConfirm, Is.False);
        Assert.That(changes, Does.Contain(nameof(vm.CanConfirm)));
        Assert.That(vm.GetSelection(), Is.Empty);
    }
}
