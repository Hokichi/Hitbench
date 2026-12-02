using Hitbench.Resources.CustomControls;
using Hitbench.Resources.DataModels;
using Hitbench.Resources.Helpers;
using Hitbench.ViewModels.Popups;
using Hitbench.Views.Popups;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA), NonParallelizable]
public sealed class MappingConflictsPopupIntegrationTests
{
    [Test]
    public void LargeConflictKeepsVirtualizedChoicesSelectable()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var files = Enumerable.Range(0, 2000).Select(i => $"samples/{i:0000}_A4.wav").ToArray();
        var vm = new MappingConflictsPopupVM([new("A4", null, files)]);
        var popup = new OHsMappingConflictsPopup(vm, _ => { }, _ => new Size(640, 400));
        using var view = new InMemoryView(popup);
        try
        {
            var radios = Descendants(view.Root).OfType<BalloonRadioButton>().ToArray();
            Assert.That(radios.Length, Is.InRange(2, files.Length - 1));
            var option = radios.First(radio => !((MappingConflictChoice)radio.DataContext).IsChecked);
            Assert.That(option.Style, Is.SameAs(popup.FindResource("OHsMappingConflictChoiceStyle")));
            option.SetCurrentValue(BalloonCheckBox.IsCheckedProperty, true);
            view.UpdateLayout();
            Assert.That(vm.Confirm()["A4"], Is.EqualTo(((MappingConflictChoice)option.DataContext).FilePath));
        }
        finally { popup.Close(); }
    }

    [Test]
    public void BulkIncomingSelectionSurvivesRowRecycling()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var rows = Hitbench.Core.Constants.InstrumentalKeys.All.Take(88)
            .Select(key => new MappingConflict(key, $"current/{key}.wav", [$"incoming/{key}.wav", $"incoming/{key} alt.wav"]))
            .ToArray();
        var vm = new MappingConflictsPopupVM(rows);
        var popup = new OHsMappingConflictsPopup(vm, _ => { }, _ => new Size(640, 400));
        using var view = new InMemoryView(popup);
        try
        {
            GetBulkButton(view, popup, "Select all existing samples").InvokeAction();
            GetBulkButton(view, popup, "Select all incoming samples").InvokeAction();
            var scroll = Descendants(view.Root).OfType<ScrollViewer>().First();
            scroll.ScrollToEnd();
            view.UpdateLayout();
            Assert.That(vm.Confirm(), Has.Count.EqualTo(rows.Length));
            Assert.That(vm.Confirm().Values, Is.All.StartsWith("incoming/"));
        }
        finally { popup.Close(); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RadioBindingsChooseOneFileAndKeyboardCompletesWithoutShowingPopup(bool cancel)
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var vm = new MappingConflictsPopupVM([new("C3", "old/C3.wav", new[] { "new/C3.wav" })]);
        bool? completed = null;
        var popup = new OHsMappingConflictsPopup(vm, value => completed = value, _ => new Size(640, 400));
        using var view = new InMemoryView(popup);
        try
        {
            Assert.That(popup.PopupTitle, Is.EqualTo("Mapping conflicts found"));
            var ok = (BalloonButton)popup.FindName("ConfirmButton");
            Assert.That(ok.Style, Is.SameAs(popup.FindResource("OHsMappingConflictConfirmActionStyle")));
            Assert.That(ok.Style.BasedOn, Is.SameAs(popup.FindResource("OHsBalloonConfirmActionStyle")));
            Assert.That(ok.ButtonIcon, Is.SameAs(popup.FindResource("Check")));
            var existing = Descendants(view.Root).OfType<BalloonRadioButton>().Single(c => c.DataContext is MappingConflictChoice { IsExisting: true });
            var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(existing);
            Assert.That(peer.GetAutomationControlType(), Is.EqualTo(System.Windows.Automation.Peers.AutomationControlType.RadioButton));
            var selection = (System.Windows.Automation.Provider.ISelectionItemProvider)peer.GetPattern(System.Windows.Automation.Peers.PatternInterface.SelectionItem);
            Assert.That(selection, Is.Not.Null);
            Assert.That(existing, Is.TypeOf<OHsMappingConflictRadioButton>());
            Assert.That(existing.Style, Is.SameAs(popup.FindResource("OHsMappingConflictChoiceStyle")));
            Assert.That(System.Windows.Automation.AutomationProperties.GetName(existing), Does.Contain("C3").And.Contain("Existing"));
            existing.SetCurrentValue(BalloonCheckBox.IsCheckedProperty, true); view.UpdateLayout();
            Assert.That(vm.Confirm()["C3"], Is.EqualTo("old/C3.wav"));
            Assert.That(popup.HandleCompletionKey(cancel ? Key.Escape : Key.Enter), Is.True);
            Assert.That(completed, Is.EqualTo(!cancel));
            Assert.That(popup.Result is null, Is.EqualTo(cancel));
        }
        finally { popup.Close(); }
    }

    [Test]
    public void BulkButtonsUpdateMultipleKeysWithoutCompleting()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var vm = new MappingConflictsPopupVM([
            new("C3", "old/C3.wav", ["new/C3.wav"]),
            new("D3", "old/D3.wav", ["new/D3.wav"]),
            new("E3", null, ["new/E3.ogg", "new/E3.wav"])
        ]);
        vm.Rows.Single(row => row.Key == "E3").IncomingChoices[1].IsChecked = true;
        bool? completed = null;
        var popup = new OHsMappingConflictsPopup(vm, value => completed = value, _ => new Size(640, 400));
        using var view = new InMemoryView(popup);
        try
        {
            var existingButton = GetBulkButton(view, popup, "Select all existing samples");
            var incomingButton = GetBulkButton(view, popup, "Select all incoming samples");
            var c3Existing = Descendants(view.Root).OfType<BalloonRadioButton>()
                .Single(radio => radio.DataContext is MappingConflictChoice { Key: "C3", IsExisting: true });
            existingButton.InvokeAction();
            Assert.That(c3Existing.IsChecked, Is.True);
            Assert.That(vm.Confirm()["D3"], Is.EqualTo("old/D3.wav"));
            Assert.That(vm.Confirm()["E3"], Is.EqualTo("new/E3.wav"));

            incomingButton.InvokeAction();
            Assert.That(c3Existing.IsChecked, Is.False);
            Assert.That(vm.Confirm()["D3"], Is.EqualTo("new/D3.wav"));
            Assert.That(completed, Is.Null);
        }
        finally { popup.Close(); }
    }

    [TestCase(true)]
    [TestCase(false)]
    public void BulkShortcutsHonorSideAvailabilityWithWorkstationTabSuppression(bool hasExisting)
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var vm = new MappingConflictsPopupVM([new("C3", hasExisting ? "old/C3.wav" : null, ["new/C3.wav"])]);
        bool? completed = null;
        var popup = new OHsMappingConflictsPopup(vm, value => completed = value, _ => new Size(640, 400));
        using var view = new InMemoryView(popup);
        try
        {
            var scope = new Grid();
            KeyboardNavigationPolicy.SetSuppressTabNavigation(scope, true);
            popup.ApplyTabNavigationOwnerScope(scope);
            KeyboardNavigationPolicy.BindSuppressionScope(view.Root, popup);

            var existingButton = GetBulkButton(view, popup, "Select all existing samples");
            var incomingButton = GetBulkButton(view, popup, "Select all incoming samples");
            Assert.Multiple(() =>
            {
                Assert.That(existingButton.IsTabStop, Is.False);
                Assert.That(incomingButton.IsTabStop, Is.False);
                Assert.That(existingButton.IsEnabled, Is.EqualTo(hasExisting));
                Assert.That(AutomationProperties.GetAcceleratorKey(existingButton), Is.EqualTo("Alt+E"));
                Assert.That(AutomationProperties.GetAcceleratorKey(incomingButton), Is.EqualTo("Alt+I"));
            });

            Assert.That(popup.HandleBulkSelectionKey(Key.E, ModifierKeys.Alt), Is.EqualTo(hasExisting));
            Assert.That(vm.Confirm()["C3"], Is.EqualTo(hasExisting ? "old/C3.wav" : "new/C3.wav"));
            Assert.That(popup.HandleBulkSelectionKey(Key.I, ModifierKeys.Alt), Is.True);
            Assert.That(vm.Confirm()["C3"], Is.EqualTo("new/C3.wav"));
            Assert.That(completed, Is.Null);
        }
        finally { popup.Close(); }
    }

    private static BalloonButton GetBulkButton(InMemoryView view, OHsMappingConflictsPopup popup, string automationName)
    {
        var element = Descendants(view.Root).OfType<FrameworkElement>()
            .Single(element => AutomationProperties.GetName(element) == automationName);
        Assert.That(element, Is.TypeOf<BalloonButton>());
        Assert.That(element.Style, Is.SameAs(popup.FindResource("OHsMappingConflictNeutralActionStyle")));
        Assert.That(element.Style.BasedOn, Is.SameAs(element.FindResource("OHsBalloonNeutralActionStyle")));
        return (BalloonButton)element;
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    { yield return root; for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) foreach (var child in Descendants(VisualTreeHelper.GetChild(root, i))) yield return child; }
}