using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using Hitbench.Core.Enums;
using Hitbench.Resources.CustomControls;
using Hitbench.Resources.DataModels;
using Hitbench.ViewModels.Popups;
using Hitbench.Views.Popups;

namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA), NonParallelizable]
public sealed class OHsBeatmapImportPopupIntegrationTests
{
    [Test]
    public void WarningAndChooserContracts()
    {
        new VolumeWheelTests().SetUp();
        var warning = new OHsBeatmapImportPopupVM(null);
        List<bool> results = [];
        var popup = new OHsBeatmapImportPopup(warning, results.Add);
        using (var view = new InMemoryView(popup, scheduleLayout: false))
        {
            view.Root.Resources.MergedDictionaries.Add(popup.Resources);
            var suppression = (CheckBox)popup.FindName("NeverShowAgainCheck");
            AssertCheckStyle(suppression);
            Assert.That(suppression.GetBindingExpression(ToggleButton.IsCheckedProperty)?.Status, Is.EqualTo(BindingStatus.Active));
            Assert.That(suppression.IsTabStop, Is.False);
            suppression.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
            Assert.That(warning.NeverShowAgain, Is.True);
            Assert.That(popup.HandleKey(Key.Enter), Is.True);
            popup.HandleKey(Key.Escape);
            Assert.That(results, Is.EqualTo(new[] { true }));
        }

        var track = new OHsBeatmapImportTrack("first/long-name.wav", "", SampleType.Clap, "Soft", [1003, 1217]);
        var vm = new OHsBeatmapImportPopupVM([track]);
        popup = new OHsBeatmapImportPopup(vm, results.Add);
        using var chooser = new InMemoryView(popup, scheduleLayout: false);
        chooser.Root.Resources.MergedDictionaries.Add(popup.Resources);
        var list = (ItemsControl)popup.FindName("TrackList");
        var import = (BalloonButton)popup.FindName("ConfirmAction");
        var include = WorkstationControlTree.Descendants(list).OfType<CheckBox>().Single();
        UiControlContract.AssertStyle<ItemsControl>(list, "OHsVirtualizedDrawerItemsStyle");
        UiControlContract.AssertStyle<BalloonButton>(import, "OHsBeatmapImportConfirmStyle");
        Assert.That(import.Style.BasedOn, Is.SameAs(import.FindResource("OHsBalloonConfirmActionStyle")));
        AssertCheckStyle(include);
        Assert.That(include.GetBindingExpression(ToggleButton.IsCheckedProperty)?.Status, Is.EqualTo(BindingStatus.Active));
        Assert.That(import.GetBindingExpression(UIElement.IsEnabledProperty)?.Status, Is.EqualTo(BindingStatus.Active));
        Assert.That(AutomationProperties.GetName(include), Is.EqualTo(track.RelativePath));
        Assert.That(WorkstationControlTree.Descendants(chooser.Root).OfType<Control>().All(control => !control.IsTabStop), Is.True);
        include.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
        Assert.That(vm.Rows[0].IsChecked, Is.False);
        Assert.That(import.IsEnabled, Is.False);
        popup.HandleKey(Key.Enter);
        Assert.That(results, Has.Count.EqualTo(1));
        popup.HandleKey(Key.Escape);
        Assert.That(results, Is.EqualTo(new[] { true, false }));
    }

    private static void AssertCheckStyle(CheckBox check)
    {
        UiControlContract.AssertStyle<CheckBox>(check, "OHsBeatmapImportCheckStyle");
        Assert.That(check.Style.BasedOn, Is.SameAs(check.FindResource("RegularCheckBoxStyle")));
    }

    [Test]
    public void ArrowNavigationCanRealizeAnUncheckedRow()
    {
        new VolumeWheelTests().SetUp();
        var vm = new OHsBeatmapImportPopupVM(Enumerable.Range(0, 150).Select(i =>
            new OHsBeatmapImportTrack($"{i}.wav", "", SampleType.Normal, "None", [i])).ToArray());
        var popup = new OHsBeatmapImportPopup(vm, _ => Assert.Fail("The chooser should remain open."));
        using var view = new InMemoryView(popup, scheduleLayout: false);
        vm.Rows[^1].IsChecked = false;
        var list = (ItemsControl)popup.FindName("TrackList");
        var first = popup.GetKeyboardTarget(Key.Home);
        Assert.That(first?.DataContext, Is.SameAs(vm.Rows[0]));
        var last = popup.GetKeyboardTarget(Key.End);
        Assert.That(last?.DataContext, Is.SameAs(vm.Rows[^1]));
        Assert.That(((CheckBox)last!).IsChecked, Is.False);
        Assert.That(list.ItemContainerGenerator.ContainerFromIndex(60), Is.Null);
        Assert.That(VirtualizingPanel.GetVirtualizationMode(list), Is.EqualTo(VirtualizationMode.Recycling));
    }
}
