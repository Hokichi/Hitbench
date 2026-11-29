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
    public void LargeConflictGroupKeepsVirtualizedChoices()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var files = Enumerable.Range(0, 2000).Select(i => $"samples/{i:0000}_A4.wav").ToArray();
        var vm = new MappingConflictsPopupVM([new("A4", null, files)]);
        var popup = new OHsMappingConflictsPopup(vm, _ => { }, _ => new Size(640, 400));
        using var view = new InMemoryView(popup);
        try
        {
            Assert.That(Descendants(view.Root).OfType<BalloonRadioButton>().Count(), Is.InRange(1, files.Length - 1));
            UiControlContract.AssertStyle<Expander>(Descendants(view.Root).OfType<Expander>().First(), typeof(Expander));
            Assert.That(vm.Confirm()["A4"], Is.EqualTo(files[0]));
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
            Assert.That(ok.Style, Is.SameAs(popup.FindResource("OHsBalloonConfirmActionStyle")));
            Assert.That(ok.ButtonIcon, Is.SameAs(popup.FindResource("Check")));
            var existing = Descendants(view.Root).OfType<BalloonRadioButton>().Single(c => c.DataContext is MappingConflictChoice { IsExisting: true });
            var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(existing);
            Assert.That(peer.GetAutomationControlType(), Is.EqualTo(System.Windows.Automation.Peers.AutomationControlType.RadioButton));
            var selection = (System.Windows.Automation.Provider.ISelectionItemProvider)peer.GetPattern(System.Windows.Automation.Peers.PatternInterface.SelectionItem);
            Assert.That(selection, Is.Not.Null);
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
    public void BulkButtonsUpdateRadioChoicesAndCollapsedGroupsWithoutCompleting()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var vm = new MappingConflictsPopupVM([
            new("C3", "old/C3.wav", ["new/C3.wav"]),
            new("D3", "old/D3.wav", ["new/D3.wav"])
        ]);
        bool? completed = null;
        var popup = new OHsMappingConflictsPopup(vm, value => completed = value, _ => new Size(640, 400));
        using var view = new InMemoryView(popup);
        try
        {
            var existingButton = GetBulkButton(view, "Select all existing samples");
            var incomingButton = GetBulkButton(view, "Select all incoming samples");
            var collapsedGroup = Descendants(view.Root).OfType<Expander>().Single(group => Equals(group.Header, "D3"));
            collapsedGroup.IsExpanded = false;
            view.UpdateLayout();

            var c3Existing = Descendants(view.Root).OfType<BalloonRadioButton>()
                .Single(radio => radio.DataContext is MappingConflictChoice { Key: "C3", IsExisting: true });
            existingButton.InvokeAction();
            Assert.That(c3Existing.IsChecked, Is.True);
            Assert.That(vm.Confirm()["D3"], Is.EqualTo("old/D3.wav"));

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

            var existingButton = GetBulkButton(view, "Select all existing samples");
            var incomingButton = GetBulkButton(view, "Select all incoming samples");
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

    private static BalloonButton GetBulkButton(InMemoryView view, string automationName)
    {
        var element = Descendants(view.Root).OfType<FrameworkElement>()
            .Single(element => AutomationProperties.GetName(element) == automationName);
        UiControlContract.AssertStyle<BalloonButton>(element, "OHsBalloonNeutralActionStyle");
        return (BalloonButton)element;
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    { yield return root; for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) foreach (var child in Descendants(VisualTreeHelper.GetChild(root, i))) yield return child; }
}