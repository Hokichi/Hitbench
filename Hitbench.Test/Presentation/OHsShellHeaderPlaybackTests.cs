using Hitbench.Views.Shell;
namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA), NonParallelizable]
public class OHsShellHeaderPlaybackTests
{
    [Test]
    public void MouseUpSeeksPlayingTransportThroughShellAndKeepsPlaybackRunning()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var messenger = new CommunityToolkit.Mvvm.Messaging.WeakReferenceMessenger();
        var settings = new StubAppSettingsService();
        var homeVm = new Hitbench.ViewModels.Shell.HomePage.HomePageVM(new StubHomeFolderService(), settings, new StubInstallationDialogService(), new ImmediateUiScheduler(), new StubProjectFileService((_, _, _) => Task.FromResult("saved.json")), messenger);
        var home = new Hitbench.Views.Pages.HomePage(homeVm);
        var audio = new StubWorkstationAudioService();
        var vm = new Hitbench.ViewModels.Shell.WorkstationPageVM(new StubWorkstationSourceService(), new Hitbench.Services.MarkerPlaybackCoordinator(audio, (_, token) => Task.Delay(Timeout.Infinite, token)), new Hitbench.Services.Ui.UiScheduler(System.Windows.Threading.Dispatcher.CurrentDispatcher));
        var page = new Hitbench.Views.Pages.WorkstationPage(vm);
        var shell = TestShell.Create(home, messenger, () => page, homeVm, settings);
        using var view = new InMemoryView(shell);
        try
        {
            shell.Receive(new Hitbench.Resources.Messages.ProjectOpenRequestedMessage("project.json"));
            view.UpdateLayout(); UiTestPump.Run(page.LoadCompletion); vm.AcknowledgePresentationReady(vm.LoadGeneration); view.UpdateLayout();
            UiTestPump.Run(vm.PlayPauseCommand.ExecuteAsync(null));
            Assert.That(vm.IsPlaying, Is.True);
            var header = (OHsShellHeader)shell.FindName("ShellHeader");
            var slider = (Hitbench.Resources.CustomControls.ValueSlider)header.FindName("PlaybackSlider");
            var seeks = audio.SeekCalls;
            Assert.That(header.CanSeekPlayback, Is.True);
            Assert.That(slider.IsEnabled, Is.True);
            Assert.That(header.PlaybackDurationSeconds, Is.EqualTo(10));
            Assert.That(header.IsWorkstationVisible, Is.True);
            Assert.That(vm.SeekCommand.CanExecute(TimeSpan.FromSeconds(7)), Is.True);
            var emitted = new List<double>(); header.AddHandler(OHsShellHeader.PlaybackSeekRequestedEvent, new System.Windows.RoutedPropertyChangedEventHandler<double>((_, e) => emitted.Add(e.NewValue)), true);
            slider.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = System.Windows.UIElement.PreviewMouseLeftButtonDownEvent });
            slider.Value = 7;
            Assert.That(audio.SeekCalls, Is.EqualTo(seeks));
            slider.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 1, System.Windows.Input.MouseButton.Left) { RoutedEvent = System.Windows.UIElement.PreviewMouseLeftButtonUpEvent });
            Assert.That(emitted, Is.EqualTo(new[] { 7d }));
            UiTestPump.Run(shell.HeaderSeekCompletion);
            Assert.That(audio.SeekCalls, Is.EqualTo(seeks + 1));
            Assert.That(vm.Position, Is.EqualTo(TimeSpan.FromSeconds(7)));
            Assert.That(slider.Value, Is.EqualTo(7).Within(.01));
            Assert.That(vm.IsPlaying, Is.True);
        }
        finally { UiTestPump.Run(page.DeactivateAsync()); home.Deactivate(); shell.Close(); }
    }
    [Test]
    public void MouseDownBeforeCaptureAllowsClickSeekDuringPositionUpdates()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var header = new OHsShellHeader { IsWorkstationVisible = true, CanSeekPlayback = true, PlaybackDurationSeconds = 10, PlaybackPositionSeconds = 2 };
        var slider = (Hitbench.Resources.CustomControls.ValueSlider)header.FindName("PlaybackSlider");
        var requested = new List<double>(); header.PlaybackSeekRequested += (_, e) => requested.Add(e.NewValue);
        slider.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = System.Windows.UIElement.PreviewMouseLeftButtonDownEvent });
        slider.Value = 7;
        header.PlaybackPositionSeconds = 3;
        Assert.That(requested, Is.Empty);
        Assert.That(slider.Value, Is.EqualTo(7));
        slider.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 1, System.Windows.Input.MouseButton.Left) { RoutedEvent = System.Windows.UIElement.PreviewMouseLeftButtonUpEvent });
        Assert.That(requested, Is.EqualTo(new[] { 7d }));
        header.PlaybackPositionSeconds = 4;
        Assert.That(slider.Value, Is.EqualTo(7));
        header.PlaybackPositionSeconds = 7.1;
        header.CompletePlaybackSeek(7);
        Assert.That(slider.Value, Is.EqualTo(7.1));
    }
    [Test]
    public void CancelAndStaleAcknowledgementsCannotCommitOrReplaceNewTarget()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var header = new OHsShellHeader { IsWorkstationVisible = true, CanSeekPlayback = true, PlaybackDurationSeconds = 10, PlaybackPositionSeconds = 2 };
        var slider = (Hitbench.Resources.CustomControls.ValueSlider)header.FindName("PlaybackSlider");
        var requests = new List<double>(); header.PlaybackSeekRequested += (_, e) => requests.Add(e.NewValue);
        header.BeginPlaybackScrub(); slider.Value = 5; header.CancelPlaybackScrub();
        Assert.That(requests, Is.Empty);
        Assert.That(slider.Value, Is.EqualTo(2));
        header.BeginPlaybackScrub(); slider.Value = 6; header.EndPlaybackScrub();
        header.BeginPlaybackScrub(); slider.Value = 8; header.EndPlaybackScrub();
        header.PlaybackPositionSeconds = 6; header.CompletePlaybackSeek(6);
        Assert.That(slider.Value, Is.EqualTo(8));
        header.PlaybackPositionSeconds = 8; header.CompletePlaybackSeek(8);
        Assert.That(requests, Is.EqualTo(new[] { 6d, 8d }));
    }
    [Test]
    public void PlaybackUpdatesDoNotSeekAndDragKeepsUserPosition()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var header = new OHsShellHeader { IsWorkstationVisible = true, CanSeekPlayback = true, PlaybackDurationSeconds = 10 };
        var slider = (Hitbench.Resources.CustomControls.ValueSlider)header.FindName("PlaybackSlider");
        UiControlContract.AssertStyle<Hitbench.Resources.CustomControls.ValueSlider>(slider, "OHsShellPlaybackSliderStyle");
        Hitbench.Resources.Helpers.KeyboardNavigationPolicy.SetSuppressTabNavigation(header, true);
        Assert.That(slider.IsTabStop, Is.False);
        var requests = new List<double>();
        header.PlaybackSeekRequested += (_, e) => requests.Add(e.NewValue);
        header.PlaybackPositionSeconds = 2;
        Assert.That(requests, Is.Empty);
        header.BeginPlaybackScrub();
        slider.Value = 7;
        header.PlaybackPositionSeconds = 3;
        Assert.That(requests, Is.Empty);
        header.EndPlaybackScrub();
        header.EndPlaybackScrub();
        Assert.That(requests, Is.EqualTo(new[] { 7d }));
        header.CanSeekPlayback = false;
        Assert.That(header.RequestPlaybackSeek(8), Is.False);
        Assert.That(header.RequestPlaybackSeek(double.NaN), Is.False);
    }
}
