using System.Windows;
using CommunityToolkit.Mvvm.Messaging;
using Hitbench.Resources.CustomControls;
using Hitbench.Resources.Messages;
using Hitbench.Services;
using Hitbench.ViewModels.Shell;
using Hitbench.ViewModels.Shell.HomePage;
using Hitbench.Views.Pages;
using Hitbench.Views.Shell;

namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA), NonParallelizable]
public sealed class OHsShellHeaderPlaybackTests
{
    private WeakReferenceMessenger messenger = null!;
    private StubAppSettingsService settings = null!;
    private StubWorkstationAudioService audio = null!;
    private MarkerPlaybackCoordinator playback = null!;
    private WorkstationPageVM vm = null!;
    private WorkstationPage page = null!;
    private MainWindow shell = null!;
    private InMemoryView view = null!;
    private readonly List<HomePage> homes = [];
    private readonly List<WorkstationPage> pages = [];
    private OHsShellHeader Header => (OHsShellHeader)shell.FindName("ShellHeader");
    private OHsWaveformOverview Overview => (OHsWaveformOverview)Header.FindName("PlaybackOverview");
    private double SurfaceWidth => ((FrameworkElement)Overview.Template.FindName("PART_OverviewSurface", Overview)).ActualWidth;

    private HomePage CreateHome()
    {
        var home = new HomePage(new HomePageVM(new StubHomeFolderService(), settings, new StubInstallationDialogService(), new ImmediateUiScheduler(), new StubProjectFileService((_, _, _) => Task.FromResult("saved.json")), messenger));
        homes.Add(home); return home;
    }
    private WorkstationPage CreatePage()
    {
        audio = new StubWorkstationAudioService(); playback = new MarkerPlaybackCoordinator(audio, Task.Delay);
        vm = new WorkstationPageVM(new StubWorkstationSourceService(), playback, new Hitbench.Services.Ui.UiScheduler(System.Windows.Threading.Dispatcher.CurrentDispatcher),
            projectFiles: new StubProjectFileService((_, _, _) => Task.FromResult("saved.json")), messenger: messenger);
        page = new WorkstationPage(vm, messenger); pages.Add(page); return page;
    }
    private void Open(string path = "project.json")
    {
        shell.Receive(new ProjectOpenRequestedMessage(path)); view.UpdateLayout(); UiTestPump.Run(page.LoadCompletion); view.UpdateLayout();
    }
    [SetUp]
    public void Setup()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        homes.Clear(); pages.Clear(); messenger = new(); settings = new();
        var home = CreateHome();
        shell = TestShell.Create(home, messenger, CreatePage, (HomePageVM)home.DataContext, settings, createHome: CreateHome);
        view = new InMemoryView(shell); Open();
    }
    [TearDown]
    public void Cleanup()
    {
        foreach (var owner in pages) UiTestPump.Run(owner.DeactivateAsync());
        foreach (var home in homes) home.Deactivate();
        view?.Dispose(); shell?.Close();
    }

    [Test]
    public void HeaderDragTurnsOffFollowWithoutSeeking()
    {
        vm.ScrollWithMarker = true;
        var seeks = audio.SeekCalls;
        Assert.That(Overview.BeginNavigation(SurfaceWidth * .6), Is.True);
        Overview.UpdateNavigation(SurfaceWidth * .7); Overview.EndNavigation(); view.UpdateLayout();
        Assert.That(vm.ScrollWithMarker, Is.False);
        Assert.That(audio.SeekCalls, Is.EqualTo(seeks));
    }

    [Test]
    public void ShellOverviewMovesViewportWithoutSeekingPlayingTransport()
    {
        vm.ScrollWithMarker = false; UiTestPump.Run(vm.PlayPauseCommand.ExecuteAsync(null));
        Assert.That(Overview.IsEnabled, Is.True); Assert.That(Overview.Data, Is.SameAs(vm.Waveform));
        var seeks = audio.SeekCalls; var position = vm.Position;
        Overview.NavigateTo(SurfaceWidth * .7); view.UpdateLayout();
        Assert.That(page.Timeline.TimelineHorizontalOffset, Is.EqualTo(.7 * page.TimelineContentWidth - page.TimelineViewportWidth / 2).Within(.01));
        Assert.That(Overview.HorizontalOffset, Is.EqualTo(page.Timeline.TimelineHorizontalOffset));
        Assert.That(audio.SeekCalls, Is.EqualTo(seeks)); Assert.That(vm.Position, Is.EqualTo(position));
        Assert.That(vm.IsPlaying, Is.True); Assert.That(vm.ScrollWithMarker, Is.False);
    }

    [TestCase(false)] [TestCase(true)]
    public void HeaderMirrorsFollowPagingZoomAndResize(bool isStatic)
    {
        vm.SetMarkerMode(isStatic); vm.ScrollWithMarker = true; view.UpdateLayout();
        UiTestPump.Run(vm.SeekCommand.ExecuteAsync(TimeSpan.FromSeconds(2)));
        UiTestPump.Run(vm.PlayPauseCommand.ExecuteAsync(null));
        audio.Snapshot = audio.Snapshot with { Position = TimeSpan.FromSeconds(4) };
        UiTestPump.Run(StubWorkstationAudioService.WaitUntilAsync(() => playback.Latest.Playback.Position >= TimeSpan.FromSeconds(4)));
        vm.RefreshPlayback(); page.Timeline.FollowPlaybackPosition(); view.UpdateLayout();
        var marker = vm.DisplayPosition.TotalSeconds / 10 * page.TimelineContentWidth;
        Assert.That(marker, Is.GreaterThanOrEqualTo(page.TimelineHorizontalOffset));
        Assert.That(marker, Is.LessThan(page.TimelineHorizontalOffset + page.TimelineViewportWidth));
        Assert.That(Overview.Position, Is.EqualTo(vm.DisplayPosition));
        Assert.That(Overview.HorizontalOffset, Is.EqualTo(page.TimelineHorizontalOffset));
        var requests = 0; Header.OverviewOffsetRequested += (_, _) => requests++;
        vm.ZoomInCommand.Execute(null); view.UpdateLayout(); view.UpdateLayout();
        shell.Width -= 120; view.UpdateLayout(); view.UpdateLayout();
        Assert.That(Overview.VisibleRegionWidth / SurfaceWidth, Is.EqualTo(page.TimelineViewportWidth / page.TimelineContentWidth).Within(.0001));
        Assert.That(Overview.VisibleRegionLeft / SurfaceWidth, Is.EqualTo(Math.Max(0, page.TimelineHorizontalOffset) / page.TimelineContentWidth).Within(.0001));
        Assert.That(requests, Is.Zero, "presentation and zoom bindings must not request navigation");
    }

    [Test]
    public void ShellKeyboardRoutingPansOverviewInsteadOfSeeking()
    {
        vm.ScrollWithMarker = false;
        page.Timeline.PanOverviewTo(.4 * page.TimelineContentWidth); view.UpdateLayout();
        var before = page.TimelineHorizontalOffset; var seeks = audio.SeekCalls;
        Assert.That(shell.HandleWindowKeyDown(true, System.Windows.Input.Key.Right, System.Windows.Input.ModifierKeys.None, false, Overview), Is.True);
        view.UpdateLayout();
        Assert.That(audio.SeekCalls, Is.EqualTo(seeks));
        Assert.That(page.TimelineHorizontalOffset, Is.EqualTo(before + page.TimelineViewportWidth / 10).Within(.01));
    }

    [TestCase(false, 2)] [TestCase(true, 2)] [TestCase(false, 7.05)] [TestCase(true, 7.05)]
    public void ZoomKeepsInspectedOverviewCenterInsteadOfFollowingMarker(bool playing, double markerSeconds)
    {
        vm.ScrollWithMarker = false;
        UiTestPump.Run(vm.SeekCommand.ExecuteAsync(TimeSpan.FromSeconds(markerSeconds)));
        if (playing) UiTestPump.Run(vm.PlayPauseCommand.ExecuteAsync(null));
        Overview.BeginNavigation(SurfaceWidth * .7); Overview.EndNavigation(); view.UpdateLayout();
        var center = (page.TimelineHorizontalOffset + page.TimelineViewportWidth / 2) / page.TimelineContentWidth;
        var position = audio.Snapshot.Position; var seeks = audio.SeekCalls;
        foreach (var zoomIn in new[] { true, true, false, false, false })
        {
            var command = zoomIn ? vm.ZoomInCommand : vm.ZoomOutCommand;
            command.Execute(null); view.UpdateLayout(); view.UpdateLayout();
            Assert.That((page.TimelineHorizontalOffset + page.TimelineViewportWidth / 2) / page.TimelineContentWidth,
                Is.EqualTo(center).Within(.000001));
            Assert.That((Overview.VisibleRegionLeft + Overview.VisibleRegionWidth / 2) / SurfaceWidth,
                Is.EqualTo(center).Within(.000001));
        }
        Assert.That(audio.Snapshot.Position, Is.EqualTo(position));
        Assert.That(audio.SeekCalls, Is.EqualTo(seeks));
        Assert.That(vm.ScrollWithMarker, Is.False);
    }

    [Test]
    public void ReturningHomeAndReplacingPageCancelOldNavigationAndBindings()
    {
        var oldVm = vm; var oldData = vm.Waveform; var control = Overview;
        Assert.That(control.BeginNavigation(SurfaceWidth * .7), Is.True);
        UiTestPump.Run(shell.ReturnHomeAsync()); view.UpdateLayout();
        Assert.That(control.IsOverviewDragging, Is.False); Assert.That(control.IsEnabled, Is.False); Assert.That(control.Data, Is.Null);
        control.UpdateNavigation(200); Assert.That(control.NavigateTo(200), Is.False);
        Open("second.json");
        var offset = page.TimelineHorizontalOffset;
        messenger.Send(new OHsWorkstationPlaybackStartingMessage(oldVm.PlaybackContextId, oldVm.LoadGeneration, TimeSpan.FromSeconds(8)));
        control.UpdateNavigation(250); view.UpdateLayout();
        Assert.That(page.TimelineHorizontalOffset, Is.EqualTo(offset));
        Assert.That(control.Data, Is.SameAs(vm.Waveform).And.Not.SameAs(oldData));
        Assert.That(messenger.IsRegistered<OHsWorkstationPlaybackStartingMessage>(pages[0]), Is.False);
        control.BeginNavigation(SurfaceWidth * .6); UiTestPump.Run(page.DeactivateAsync());
        Assert.That(control.IsOverviewDragging, Is.False); Assert.That(control.IsEnabled, Is.False);
    }
}
