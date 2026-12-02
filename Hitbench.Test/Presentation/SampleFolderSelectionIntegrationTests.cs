using Hitbench.Resources.CustomControls;
using Hitbench.Resources.DataModels;
using Hitbench.Services;
using Hitbench.ViewModels.Popups;
using Hitbench.Views.Popups;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Hitbench.Resources.Helpers;

namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA), NonParallelizable]
public sealed class SampleFolderSelectionIntegrationTests
{
    [Test]
    public void SampleFolderReusesTransportAndSpaceDoesNotCheckFiles()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var browser = new StubSampleBrowserService();
        var audio = new SampleBrowserEntry(Path.Combine(browser.RootPath, "C3.wav"), "C3.wav", false);
        browser.Entries[browser.RootPath] = [audio];
        var preview = new StubSamplePreviewService();
        var vm = new SampleLoaderPopupVM(browser, preview, new ImmediateUiScheduler(), new PlaybackVolumeSettings()) { AutoPlaySamples = false };
        var popup = new SampleLoaderPopup(vm, _ => { }, _ => new Size(640, 400));
        UiTestPump.Run(popup.InitializeAsync(new SamplePickerContext(null, browser.RootPath, SampleSelectionMode.Folder), default));
        using var view = new InMemoryView(popup);
        using var input = new InMemoryPresentationSource();
        try
        {
            var list = (ListBox)popup.FindName("DirectoryContents");
            list.SelectedItem = audio;
            UiTestPump.Run(vm.SelectAsync(audio));
            view.UpdateLayout();
            var autoplay = (CheckBox)popup.FindName("AutoPlayCheckBox");
            Assert.That(autoplay.Visibility, Is.EqualTo(Visibility.Visible));
            Assert.That(autoplay.Template, Is.SameAs(popup.FindResource("RegularCheckBoxTemplate")));
            var play = (BalloonButton)popup.FindName("PreviewButton");
            var stop = (BalloonButton)popup.FindName("StopPreviewButton");
            var waveform = (WaveformView)popup.FindName("PreviewWaveform");
            Assert.That(play.Style, Is.SameAs(popup.FindResource("SampleLoaderPreviewStyle")));
            Assert.That(stop.Style, Is.SameAs(play.Style));
            Assert.That(play.Command, Is.SameAs(vm.PlayPreviewCommand));
            Assert.That(stop.Command, Is.SameAs(vm.StopPreviewCommand));
            Assert.That(waveform.SeekCommand, Is.SameAs(vm.SeekPreviewCommand));
            Assert.That(((FrameworkElement)popup.FindName("BasketPane")).Visibility, Is.EqualTo(Visibility.Collapsed));
            Assert.That(KeyboardNavigation.GetIsTabStop(play), Is.False);
            list.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, input, 0, Key.Space) { RoutedEvent = UIElement.PreviewKeyDownEvent });
            UiTestPump.Run(vm.TogglePreviewCommand.ExecutionTask ?? Task.CompletedTask);
            Assert.That(preview.PlayedPaths, Is.EqualTo(new[] { audio.FullPath }));
            list.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, input, 0, Key.Space) { RoutedEvent = UIElement.PreviewKeyDownEvent });
            UiTestPump.Run(vm.TogglePreviewCommand.ExecutionTask ?? Task.CompletedTask);
            Assert.That(preview.Playing, Is.False);
            Assert.That(audio.IsChecked, Is.False);
            Assert.That(vm.SelectedSamples, Is.Empty);
        }
        finally { UiTestPump.Run(popup.DeactivateAsync()); popup.Close(); }
    }

    [Test]
    public void FolderPreviewFocusOrderSkipsUnavailableControls()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var browser = new StubSampleBrowserService();
        var folder = new SampleBrowserEntry(Path.Combine(browser.RootPath, "Piano"), "Piano", true);
        var audio = new SampleBrowserEntry(Path.Combine(browser.RootPath, "C3.wav"), "C3.wav", false);
        browser.Entries[browser.RootPath] = [folder, audio];
        var vm = new SampleLoaderPopupVM(browser, new StubSamplePreviewService(), new ImmediateUiScheduler(), new PlaybackVolumeSettings()) { AutoPlaySamples = false };
        var popup = new SampleLoaderPopup(vm, _ => { }, _ => new Size(640, 400));
        UiTestPump.Run(popup.InitializeAsync(new SamplePickerContext(null, browser.RootPath, SampleSelectionMode.Folder), default));
        using var view = new InMemoryView(popup);
        try
        {
            var list = (ListBox)popup.FindName("DirectoryContents");
            var waveform = (WaveformView)popup.FindName("PreviewWaveform");
            var autoplay = (CheckBox)popup.FindName("AutoPlayCheckBox");
            var confirm = (BalloonButton)popup.FindName("ImportButton");
            KeyboardNavigationPolicy.SetSuppressTabNavigation(view.Root, true);
            Assert.That(popup.GetNextFolderPreviewFocusTarget(list), Is.SameAs(autoplay));
            UiTestPump.Run(vm.SelectAsync(folder));
            UiTestPump.Run(vm.SelectAsync(audio));
            view.UpdateLayout();
            Assert.That(popup.GetNextFolderPreviewFocusTarget(list), Is.SameAs(waveform));
            Assert.That(popup.GetNextFolderPreviewFocusTarget(waveform), Is.SameAs(autoplay));
            Assert.That(popup.GetNextFolderPreviewFocusTarget(autoplay), Is.SameAs(confirm));
            Assert.That(popup.GetNextFolderPreviewFocusTarget(confirm), Is.SameAs(list));
            Assert.That(KeyboardNavigation.GetIsTabStop(waveform), Is.False);
            Assert.That(autoplay.IsTabStop, Is.False);
            Assert.That(confirm.IsTabStop, Is.False);
            Assert.That(confirm.ToolTip, Is.EqualTo(folder.FullPath));
            Assert.That(System.Windows.Automation.AutomationProperties.GetHelpText(confirm), Is.EqualTo(folder.FullPath));
        }
        finally { UiTestPump.Run(popup.DeactivateAsync()); popup.Close(); }
    }

    [Test]
    public void FolderModeUsesExistingActionContractAndReturnsFolder()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var browser = new StubSampleBrowserService(); browser.Entries[browser.RootPath] = [];
        var vm = new SampleLoaderPopupVM(browser, new StubSamplePreviewService(), new ImmediateUiScheduler(), new PlaybackVolumeSettings());
        vm.ConfigureSelectionMode(SampleSelectionMode.Folder);
        bool? completion = null;
        var popup = new SampleLoaderPopup(vm, result => completion = result, _ => new Size(640, 400));
        UiTestPump.Run(popup.InitializeAsync(browser.RootPath, default));
        using var view = new InMemoryView(popup);
        try
        {
            var confirm = (BalloonButton)popup.FindName("ImportButton");
            Assert.That(confirm.Style, Is.SameAs(popup.FindResource("OHsBalloonConfirmActionStyle")));
            Assert.That(confirm.ButtonText, Is.EqualTo("Select folder"));
            Assert.That(confirm.IsEnabled, Is.True); Assert.That(confirm.IsTabStop, Is.True);
            vm.DirectoryError = "Folder unavailable"; view.UpdateLayout();
            Assert.That(confirm.IsEnabled, Is.False);
            vm.DirectoryError = null; view.UpdateLayout();
            Assert.That(confirm.IsEnabled, Is.True);
            Assert.That(((CheckBox)popup.FindName("AutoPlayCheckBox")).Visibility, Is.EqualTo(Visibility.Collapsed));
            Assert.That(((Grid)popup.FindName("SelectedFileDetails")).Visibility, Is.EqualTo(Visibility.Collapsed));
            Assert.That(popup.GetNextFolderPreviewFocusTarget(confirm), Is.Null);
            confirm.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.That(completion, Is.True); Assert.That(popup.Result, Is.EqualTo(new[] { browser.RootPath }));
        }
        finally { UiTestPump.Run(popup.DeactivateAsync()); popup.Close(); }
    }
}
