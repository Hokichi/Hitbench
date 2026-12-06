using CommunityToolkit.Mvvm.Messaging;
using Hitbench.Resources.CustomControls;
using Hitbench.Services;
using Hitbench.ViewModels.Shell;
using Hitbench.ViewModels.Shell.HomePage;
using Hitbench.Views.Pages;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;

namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA), NonParallelizable]
public sealed class OHsWorkstationSpeedTests
{
    [Test]
    public void SpeedUsesSharedSegmentedStyleContracts()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var page = WorkstationTestPage.Create();
        try
        {
            var group = SpeedGroup(page);
            UiControlContract.AssertStyle<SegmentedToggleGroup>(group, "OHsWorkstationPlaybackSpeedStyle");
            Assert.That(group.Style.BasedOn, Is.SameAs(group.FindResource(typeof(SegmentedToggleGroup))));
            foreach (var option in group.Items.OfType<SegmentedToggleOption>())
            {
                UiControlContract.AssertStyle<SegmentedToggleOption>(option, "OHsWorkstationPlaybackSpeedOptionStyle");
                Assert.That(option.Style.BasedOn, Is.SameAs(option.FindResource(typeof(SegmentedToggleOption))));
            }
        }
        finally { UiTestPump.Run(page.DeactivateAsync()); }
    }

    [Test]
    public void SpeedOptionsSelectThroughAutomationAndRemainOutsideTabTraversal()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var page = WorkstationTestPage.Create();
        var vm = (WorkstationPageVM)page.DataContext;
        using var view = new InMemoryView(new Window { Content = page, Width = 640 }, scheduleLayout: false);
        try
        {
            var group = SpeedGroup(page);
            var options = group.Items.OfType<SegmentedToggleOption>().ToDictionary(option => (double)option.Value!);
            Assert.That(options.Keys, Is.EquivalentTo(new[] { 0.25, 0.5, 0.75, 1.0 }));
            Assert.That(group.Items.Count, Is.EqualTo(options.Count));
            Assert.That(group.IsEnabled, Is.False);
            Assert.That(group.SelectedValue, Is.EqualTo(1.0));
            Assert.That(AutomationProperties.GetName(group), Is.EqualTo("Playback speed"));
            Assert.That(group.IsTabStop, Is.False);
            Assert.That(options.Values.Select(option => option.IsTabStop), Is.All.False);

            UiTestPump.Run(vm.LoadAsync("project.json", default));
            vm.AcknowledgePresentationReady(vm.LoadGeneration);
            view.UpdateLayout();
            Assert.That(group.IsEnabled, Is.True);
            foreach (var speed in new[] { 0.25, 0.5, 0.75, 1.0 })
            {
                var peer = UIElementAutomationPeer.CreatePeerForElement(options[speed])!;
                Assert.That(peer.GetName(), Is.Not.Empty);
                Assert.That(peer.GetAutomationControlType(), Is.EqualTo(AutomationControlType.RadioButton));
                ((ISelectionItemProvider)peer.GetPattern(PatternInterface.SelectionItem)!).Select();
                UiTestPump.Run(vm.SetPlaybackSpeedCommand.ExecutionTask ?? Task.CompletedTask);
                Assert.That(vm.PlaybackSpeed, Is.EqualTo(speed));
                Assert.That(group.SelectedValue, Is.EqualTo(speed));
                Assert.That(options.Values.Where(option => option.IsChecked == true), Is.EqualTo(new[] { options[speed] }));
            }
        }
        finally { UiTestPump.Run(page.DeactivateAsync()); }
    }

    [TestCase(FlowDirection.LeftToRight, Key.Right)]
    [TestCase(FlowDirection.RightToLeft, Key.Left)]
    public void SpeedNavigationTakesPriorityOnlyWhenSpeedOwnsInput(FlowDirection direction, Key forward)
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var audio = new StubWorkstationAudioService();
        var vm = new WorkstationPageVM(new StubWorkstationSourceService(), new MarkerPlaybackCoordinator(audio, Task.Delay), new ImmediateUiScheduler());
        var page = new WorkstationPage(vm) { FlowDirection = direction };
        var messenger = new WeakReferenceMessenger();
        var settings = new StubAppSettingsService();
        var home = new HomePageVM(new StubHomeFolderService(), settings, new StubInstallationDialogService(),
            new ImmediateUiScheduler(), new StubProjectFileService((_, _, _) => Task.FromResult("unused.json")), messenger);
        var shell = TestShell.Create(new HomePage(home), messenger, () => page, home, settings);
        ((ContentControl)shell.FindName("PageHost")).Content = page;
        using var view = new InMemoryView(shell, scheduleLayout: false);
        try
        {
            Assert.That(shell.HandleWindowKeyDown(true, Key.F7, ModifierKeys.None, false, page), Is.False);
            UiTestPump.Run(vm.LoadAsync("project.json", default));
            vm.AcknowledgePresentationReady(vm.LoadGeneration);
            view.UpdateLayout();
            var group = SpeedGroup(page);
            var normal = group.Items.OfType<SegmentedToggleOption>().Single(option => Equals(option.Value, 1.0));
            Assert.That(shell.HandleWindowKeyDown(false, Key.F7, ModifierKeys.None, false, page), Is.False);
            Assert.That(shell.HandleWindowKeyDown(true, Key.F7, ModifierKeys.None, false, new TextBox()), Is.False);
            Assert.That(shell.HandleWindowKeyDown(true, Key.F7, ModifierKeys.None, false, page), Is.True);
            Assert.That(FocusManager.GetFocusedElement(FocusManager.GetFocusScope(normal)), Is.SameAs(normal));

            var seeks = audio.SeekCalls;
            Press(normal, forward);
            Assert.That(vm.PlaybackSpeed, Is.EqualTo(0.25));
            var quarter = group.Items.OfType<SegmentedToggleOption>().Single(option => Equals(option.Value, 0.25));
            Press(quarter, Key.End);
            Assert.That(vm.PlaybackSpeed, Is.EqualTo(1.0));
            Press(normal, Key.Home);
            Assert.That(vm.PlaybackSpeed, Is.EqualTo(0.25));
            Assert.That(audio.SeekCalls, Is.EqualTo(seeks));
            Assert.That(shell.HandleWindowKeyDown(true, Key.Right, ModifierKeys.None, false, page), Is.True);
            UiTestPump.Run(page.PlaybackInputCompletion);
            Assert.That(audio.SeekCalls, Is.EqualTo(seeks + 1));

            page.ShowVolumeOverlay(false, default, false, false);
            Assert.That(group.IsEnabled, Is.False);
            var focusScope = FocusManager.GetFocusScope(normal);
            FocusManager.SetFocusedElement(focusScope, page.ApplicationVolumeWheel);
            Assert.That(shell.HandleWindowKeyDown(true, Key.F7, ModifierKeys.None, false, page), Is.True);
            Assert.That(FocusManager.GetFocusedElement(focusScope), Is.SameAs(page.ApplicationVolumeWheel));
            page.DismissVolumeOverlay();
        }
        finally
        {
            UiTestPump.Run(page.DeactivateAsync());
            shell.Close();
        }

        void Press(SegmentedToggleOption option, Key key)
        {
            Assert.That(shell.HandleWindowKeyDown(true, key, ModifierKeys.None, false, option), Is.False);
            var source = PresentationSource.FromVisual(option)!;
            option.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            UiTestPump.Run(vm.SetPlaybackSpeedCommand.ExecutionTask ?? Task.CompletedTask);
        }
    }

    private static SegmentedToggleGroup SpeedGroup(WorkstationPage page)
    {
        var group = page.Toolbar.FindName("PlaybackSpeedGroup");
        Assert.That(group, Is.InstanceOf<SegmentedToggleGroup>());
        return (SegmentedToggleGroup)group!;
    }
}
