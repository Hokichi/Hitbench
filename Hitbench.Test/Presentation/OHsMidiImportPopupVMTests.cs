using System.Globalization;
using Hitbench.Core.Entities;
using Hitbench.Resources.DataModels;
using Hitbench.ViewModels.Popups;

namespace Hitbench.Test.Presentation;

public class OHsMidiImportPopupVMTests
{
    [Test]
    public void DraftsSurviveNavigationAndReviewNamesMatchTheAcceptedSelection()
    {
        var source = new OHsMidiImportSource("song.mid", 480, false, [new(0, 500000, 0)],
            [new(1, 1, "Piano", [new(60, 0, 0)]), new(1, 2, "Piano", [new(64, 0, 0)])], 1, [],
            [new(0, "Tempo", 0, false), new(1, "Piano", 1, false)]);
        var vm = new OHsMidiImportPopupVM(source, [new() { BPM = 180 }], ["keys"]);
        Assert.That(vm.Tracks[0].CanSelect, Is.False);
        vm.Tracks[0].IsSelected = true;
        Assert.That(vm.Tracks[0].IsSelected, Is.False);
        var piano = vm.Tracks[1];
        piano.Name = " ";
        Assert.That(vm.NextCommand.CanExecute(null), Is.False);
        piano.Name = "Keys";
        vm.OpenColorPanel(1, "#FFFFFF");
        vm.SaveColorCommand.Execute(null);
        Assert.That(piano.Color, Is.Null);
        vm.OpenColorPanel(1, "#FFFFFF");
        vm.ColorDraft = "#C164A0";
        Assert.That(vm.NextCommand.CanExecute(null), Is.False);
        vm.CancelColorCommand.Execute(null);
        Assert.That(piano.Color, Is.Null);
        vm.OpenColorPanel(1, "#FFFFFF");
        vm.ColorDraft = "#C164A0";
        vm.SaveColorCommand.Execute(null);
        piano.IsSelected = false;
        Assert.That(vm.NextCommand.CanExecute(null), Is.False);
        piano.IsSelected = true;
        vm.NextCommand.Execute(null);
        Assert.That(vm.CurrentStep, Is.EqualTo(OHsMidiImportStep.Conflicts));
        Assert.That(vm.SelectedMode, Is.EqualTo(OHsMidiImportMode.ProjectBpm));
        Assert.That(vm.HasExclusions, Is.True);
        Assert.That(vm.GetSelection(), Is.Null);
        vm.SelectedMode = OHsMidiImportMode.ClosestBeat;
        vm.BackCommand.Execute(null);
        Assert.That(piano.Name, Is.EqualTo("Keys"));
        Assert.That(piano.Color, Is.EqualTo("#C164A0"));
        vm.NextCommand.Execute(null);
        vm.NextCommand.Execute(null);
        Assert.That(vm.ReviewTargets.Select(t => t.Name), Is.EqualTo(new[] { "Keys (1)", "Keys (2)" }));
        Assert.That(vm.GetSelection()!.Targets, Is.EqualTo(vm.ReviewTargets));
        Assert.That(vm.GetSelection()!.Mode, Is.EqualTo(OHsMidiImportMode.ClosestBeat));
    }

    [Test]
    public void TimingChoiceRetainsTypedSelection()
    {
        var vm = new OHsMidiImportPopupVM(Services.OHsMidiImportMapperTests.Source(), [new() { Offset = 0, BPM = 180 }]);
        Assert.That(vm.SelectedMode, Is.EqualTo(OHsMidiImportMode.AsIs));
        vm.SelectedMode = OHsMidiImportMode.ProjectBpm;
        Assert.That(vm.SelectedMode, Is.EqualTo(OHsMidiImportMode.ProjectBpm));
        vm.NextCommand.Execute(null);
        Assert.That(vm.CanAdvance, Is.True);
        vm.SelectedMode = (OHsMidiImportMode)99;
        Assert.That(vm.CanAdvance, Is.False);
    }

    [Test]
    public void FullTimingDataRemainsAvailableForVariableMaps()
    {
        var vm = new OHsMidiImportPopupVM(Services.OHsMidiImportMapperTests.Source(), [new() { Offset = -100, BPM = 180 }, new() { Offset = 1000, BPM = 240 }]);
        Assert.That(vm.MidiBpmText, Does.Contain(120.ToString(CultureInfo.CurrentCulture)));
        Assert.That(vm.ProjectBpmText, Does.Contain(180.ToString(CultureInfo.CurrentCulture)));
        Assert.That(vm.FullTimingText, Does.Contain("240").And.Contain("1000").And.Contain("-100"));
    }

    [Test]
    public void TimingSummaryUsesFirstEffectiveProjectPoint()
    {
        var vm = new OHsMidiImportPopupVM(Services.OHsMidiImportMapperTests.Source(),
            [new() { Offset = 500, BPM = 240 }, new() { Offset = 0, BPM = 100 }, new() { Offset = 0, BPM = 180 }]);
        Assert.That(vm.ProjectBpmText, Does.StartWith("180 BPM"));
        Assert.That(vm.FullTimingText, Does.Contain("500 ms: 240 BPM"));
        Assert.That(vm.FullTimingText, Does.Not.Contain("0 ms: 100 BPM"));
    }
}
