using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Hitbench.Resources.CustomControls;
using Hitbench.Resources.DataModels;
using Hitbench.ViewModels.Popups;
using Hitbench.Views.Popups;

namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA), NonParallelizable]
public class OHsMidiImportPopupIntegrationTests
{
    [Test]
    public void TrackEditorsUseSharedContractsAndKeepLocalKeyboardInput()
    {
        new VolumeWheelTests().SetUp();
        var vm = new OHsMidiImportPopupVM(Services.OHsMidiImportMapperTests.Source(), [new() { BPM = 180 }]);
        var popup = new OHsMidiImportPopup(vm, _ => Assert.Fail("The popup should stay open."));
        using var view = new InMemoryView(popup, scheduleLayout: false);
        view.Root.Resources.MergedDictionaries.Add(popup.Resources);
        var list = (ListBox)popup.FindName("TrackList");
        var item = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0);
        var children = WorkstationControlTree.Descendants(item).ToArray();
        var include = children.OfType<CheckBox>().Single();
        var name = children.OfType<TextBox>().Single();
        var swatch = children.OfType<Button>().Single();
        UiControlContract.AssertStyle<CheckBox>(include, "RegularCheckBoxStyle");
        UiControlContract.AssertStyle<TextBox>(name, "OHsTrackAppearanceNameInputStyle");
        UiControlContract.AssertStyle<Button>(swatch, "OHsMidiTrackColorActionStyle");
        Assert.That(popup.GetFocusTarget(include, false), Is.SameAs(name));
        Assert.That(popup.GetFocusTarget(swatch, true), Is.SameAs(name));
        Assert.That(popup.HandleKey(Key.Left, name), Is.False);
        Assert.That(popup.HandleKey(Key.Enter, name), Is.False);
        swatch.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, swatch));
        Assert.That(vm.IsColorPanelOpen, Is.True);
        Assert.That(list.IsEnabled, Is.False);
        popup.HandleKey(Key.Escape);
        Assert.That(list.IsEnabled, Is.True);
        Assert.That(vm.CurrentStep, Is.EqualTo(OHsMidiImportStep.Tracks));
    }

    [Test]
    public void KeyboardChoiceAcceptsOnlyOnceAndUsesSharedContracts()
    {
        new VolumeWheelTests().SetUp();
        var vm = new OHsMidiImportPopupVM(Services.OHsMidiImportMapperTests.Source(), [new() { Offset = 0, BPM = 180 }]);
        var completions = new List<bool>();
        var popup = new OHsMidiImportPopup(vm, accepted => completions.Add(accepted));
        using var view = new InMemoryView(popup, scheduleLayout: false);
        view.Root.Resources.MergedDictionaries.Add(popup.Resources);
        var modes = (SegmentedToggleGroup)popup.FindName("TimingModes");
        UiControlContract.AssertStyle<SegmentedToggleGroup>(modes, "OHsMidiModesStyle");
        foreach (var option in modes.Items.OfType<SegmentedToggleOption>())
        {
            UiControlContract.AssertStyle<SegmentedToggleOption>(option, "OHsMidiModeStyle");
            Assert.That(option.IsTabStop, Is.False);
        }
        var back = (BalloonButton)popup.FindName("BackAction");
        var import = (BalloonButton)popup.FindName("ForwardAction");
        UiControlContract.AssertStyle<BalloonButton>(import, "OHsBalloonConfirmActionStyle");
        Assert.That(import.IsTabStop, Is.False);
        Assert.That(WorkstationControlTree.Descendants(view.Root).OfType<Control>().All(c => !c.IsTabStop), Is.True);
        Assert.That(back.Visibility, Is.EqualTo(Visibility.Collapsed));
        popup.TryComplete(true);
        Assert.That(completions, Is.Empty);
        popup.HandleKey(Key.Enter);
        popup.ApplyStep(false);
        Assert.That(vm.CurrentStep, Is.EqualTo(OHsMidiImportStep.Conflicts));
        Assert.That(back.Visibility, Is.EqualTo(Visibility.Visible));
        Assert.That(import.ButtonText, Is.EqualTo("Next"));
        popup.HandleKey(Key.Down); popup.HandleKey(Key.Down);
        Assert.That(vm.SelectedMode, Is.EqualTo(OHsMidiImportMode.ProjectBpm));
        popup.HandleKey(Key.Enter);
        popup.ApplyStep(false);
        Assert.That(import.ButtonText, Is.EqualTo("Import"));
        Assert.That(import.ButtonIcon, Is.SameAs(import.FindResource("Download")));
        Assert.That(completions, Is.Empty);
        popup.HandleKey(Key.Enter); popup.HandleKey(Key.Enter);
        Assert.That(completions, Is.EqualTo(new[] { true }));
    }

    [Test]
    public void EscapeDiscardsCleanWizardButProtectsEdits()
    {
        new VolumeWheelTests().SetUp();
        bool? accepted = null;
        var vm = new OHsMidiImportPopupVM(Services.OHsMidiImportMapperTests.Source(), [new() { Offset = 0, BPM = 180 }]);
        var popup = new OHsMidiImportPopup(vm, value => accepted = value);
        using var view = new InMemoryView(popup, scheduleLayout: false);
        var track = vm.Tracks.Single();
        track.Name = "Edited";
        popup.HandleKey(Key.Escape);
        Assert.That(accepted, Is.Null);
        vm.OpenColorPanel(track.TrackIndex, "#FFFFFF");
        var picker = (OHsColorPicker)popup.FindName("ColorInput");
        var hue = (ValueSlider)popup.FindName("HueInput");
        UiControlContract.AssertStyle<OHsColorPicker>(picker, "OHsTrackColorPickerStyle");
        UiControlContract.AssertStyle<ValueSlider>(hue, "OHsTrackHueSliderStyle");
        Assert.That(popup.GetFocusTarget(picker, false), Is.SameAs(hue));
        vm.ColorDraft = "#123456";
        popup.HandleKey(Key.Escape);
        Assert.That(vm.IsColorPanelOpen, Is.False);
        Assert.That(track.Color, Is.Null);
        Assert.That(accepted, Is.Null);
        track.Name = track.SuggestedName;
        popup.HandleKey(Key.Escape);
        Assert.That(accepted, Is.False);
    }
}
