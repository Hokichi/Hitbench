using CommunityToolkit.Mvvm.Messaging;
using Hitbench.Services.Ui;
using Hitbench.ViewModels.Shell.HomePage;
using Hitbench.Views.Pages;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA), NonParallelizable]
public class MainWindowBackgroundDragTests
{
    private MainWindow window = null!;
    private HomePageVM vm = null!;
    private Border root = null!;
    private readonly List<string> calls = [];
    private bool held;
    private bool releaseDuringPositioning;
    private bool deferStateRequest;
    private WindowState stateAtMove;
    private Rect movedBounds;
    private static readonly Point Origin = new(-960, 540);
    private static readonly Rect Bounds = new(-1920, 0, 1920, 1080);

    [SetUp]
    public void SetUp()
    {
        new SongsResponsiveLayoutTests().SetUp();
        var messenger = new WeakReferenceMessenger();
        var settings = new StubAppSettingsService();
        vm = new HomePageVM(new StubHomeFolderService(), settings,
            new StubInstallationDialogService(), new ImmediateUiScheduler(),
            new StubProjectFileService((_, _, _) => Task.FromResult("saved.json")), messenger);
        calls.Clear();
        held = true;
        releaseDuringPositioning = false;
        deferStateRequest = false;
        stateAtMove = WindowState.Minimized;
        movedBounds = Rect.Empty;
        window = TestShell.Create(new HomePage(vm), messenger, WorkstationTestPage.Create, vm, settings,
            state => { calls.Add(state.ToString()); if (!deferStateRequest) window.WindowState = state; },
            () => calls.Add("Drag"), bounds =>
            {
                calls.Add("Move");
                stateAtMove = window.WindowState;
                movedBounds = bounds;
                if (releaseDuringPositioning) held = false;
            }, () => held);
        window.WindowState = WindowState.Maximized;
        root = (Border)window.FindName("ShellRoot");
    }

    [TearDown]
    public void TearDown() => window.Close();

    private bool Press(int count = 1) => window.HandleBackgroundMouseDown(root, count, true, Origin, Bounds, 1, 1);

    private bool Move(double x = 100, double y = 100, bool pressed = true, double dpiX = 1, double dpiY = 1) =>
        window.HandleBackgroundMouseMove(pressed, new Point(Origin.X + x, Origin.Y + y), Bounds, dpiX, dpiY);

    [Test]
    public void RestoreGripUsesNegativeMonitorAndFractionalDpi()
    {
        Assert.That(OHsWindowFrame.GetRestoreBounds(new Point(-960, 540), new Point(768, 360),
            new Size(1536, 720), new Size(1024, 640), 1.25, 1.5),
            Is.EqualTo(new Rect(-1600, 0, 1280, 960)));
    }

    [Test]
    public void RestoreRetainsOriginalHeaderGripAfterPointerMoves()
    {
        Assert.That(OHsWindowFrame.GetRestoreBounds(new Point(-860, 130), new Point(768, 20),
            new Size(1536, 720), new Size(1024, 640), 1.25, 1.5),
            Is.EqualTo(new Rect(-1500, 100, 1280, 960)));
    }

    [Test]
    public void DragRestoresSynchronouslyEvenWhenWindowStateCommandsAreDeferred()
    {
        deferStateRequest = true;
        window.ApplySettings(new() { RestoredWidth = 1024, RestoredHeight = 640, IsMaximized = true });
        Assert.That(window.HandleBackgroundMouseDown(root, 1, true, new Point(-960, 30), Bounds, 1.25, 1.5), Is.True);

        Assert.That(window.HandleBackgroundMouseMove(true, new Point(-860, 130), Bounds, 1.25, 1.5), Is.True);

        Assert.That(stateAtMove, Is.EqualTo(WindowState.Normal), "Restore must finish before applying cursor-anchored bounds.");
        Assert.That(movedBounds, Is.EqualTo(new Rect(-1500, 100, 1280, 960)));
        Assert.That(calls, Is.EqualTo(new[] { "Move", "Drag" }), "Dragging must not queue another restore command.");
    }

    [TestCase(false), TestCase(true)]
    public void RootDragRestoresAfterMovementAndRechecksButton(bool release)
    {
        releaseDuringPositioning = release;
        Assert.That(window.HandleBackgroundMouseDown(root.Child, 1, true, Origin, Bounds, 1, 1), Is.False);
        Assert.That(window.HandleBackgroundMouseDown(new TextBlock(), 1, true, Origin, Bounds, 1, 1), Is.False);
        vm.IsInteractionBlocked = true;
        Assert.That(window.HandleBackgroundMouseDown(root, 1, true, new Point(), new Rect(0, 0, 1920, 1080), 1, 1), Is.False);
        vm.IsInteractionBlocked = false;
        Assert.That(window.HandleBackgroundMouseDown(root, 1, false, new Point(), new Rect(0, 0, 1920, 1080), 1, 1), Is.False);
        Assert.That(Press(), Is.True);
        Assert.That(calls, Is.Empty);
        Assert.That(Move(), Is.True);
        Assert.That(calls, Is.EqualTo(release ? new[] { "Move" } : new[] { "Move", "Drag" }));
        Assert.That(window.WindowState, Is.EqualTo(WindowState.Normal));
        calls.Clear();
        Assert.That(Move(), Is.False);
        Assert.That(calls, Is.Empty);
    }

    [Test]
    public void MaximizedSingleClickDoesNotRestore()
    {
        Press();
        root.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
        { RoutedEvent = Mouse.MouseUpEvent });
        Assert.That(Move(), Is.False);
        Assert.That(window.WindowState, Is.EqualTo(WindowState.Maximized));
        Assert.That(calls, Is.Empty);
    }

    [TestCase(true, 1, 1), TestCase(false, 1, 1)]
    [TestCase(true, 1.25, 1.5), TestCase(false, 1.25, 1.5)]
    public void MaximizedDragWaitsForEitherAxisThreshold(bool horizontal, double dpiX, double dpiY)
    {
        window.HandleBackgroundMouseDown(root, 1, true, Origin, Bounds, dpiX, dpiY);
        double x = SystemParameters.MinimumHorizontalDragDistance * dpiX;
        double y = SystemParameters.MinimumVerticalDragDistance * dpiY;
        Assert.That(Move(x / 2, y / 2, dpiX: dpiX, dpiY: dpiY), Is.False);
        Assert.That(Move(x, y, dpiX: dpiX, dpiY: dpiY), Is.False);
        Assert.That(calls, Is.Empty);
        Assert.That(window.WindowState, Is.EqualTo(WindowState.Maximized));
        Assert.That(Move(horizontal ? -x - 1 : 0, horizontal ? 0 : -y - 1,
            dpiX: dpiX, dpiY: dpiY), Is.True);
        Assert.That(calls, Is.EqualTo(new[] { "Move", "Drag" }));
    }

    [TestCase(WindowState.Maximized, WindowState.Normal)]
    [TestCase(WindowState.Normal, WindowState.Maximized)]
    public void DoubleClickTogglesOnce(WindowState initial, WindowState expected)
    {
        window.WindowState = initial;
        if (initial == WindowState.Maximized) Press();
        Assert.That(Press(2), Is.True);
        Assert.That(calls, Is.EqualTo(new[] { expected.ToString() }));
        Assert.That(window.WindowState, Is.EqualTo(expected));
        Assert.That(Move(), Is.False);
    }

    [Test]
    public void NormalSinglePressStartsExistingDrag()
    {
        window.WindowState = WindowState.Normal;
        Assert.That(Press(), Is.True);
        Assert.That(calls, Is.EqualTo(new[] { "Drag" }));
    }

    [Test]
    public void SongProcessingDoesNotCancelWindowDragging()
    {
        Press(); calls.Clear();
        vm.IsProcessing = true;
        Assert.That(Move(), Is.True);
        Assert.That(calls, Does.Contain("Drag"));
    }

    [TestCase("release"), TestCase("capture"), TestCase("deactivate"), TestCase("close")]
    [TestCase("state"), TestCase("blocked"), TestCase("modal"), TestCase("popup")]
    public void CancelledOrInvalidatedGestureDoesNotResume(string reason)
    {
        Press();
        calls.Clear();
        switch (reason)
        {
            case "release": Move(pressed: false); break;
            case "capture":
                root.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0)
                { RoutedEvent = Mouse.LostMouseCaptureEvent }); break;
            case "deactivate": window.OnWindowDeactivated(window, EventArgs.Empty); break;
            case "close": window.Close(); break;
            case "state": window.WindowState = WindowState.Normal; window.WindowState = WindowState.Maximized; break;
            case "blocked": vm.IsInteractionBlocked = true; vm.IsInteractionBlocked = false; break;
            case "modal": ComponentDispatcher.PushModal(); ComponentDispatcher.PopModal(); break;
            case "popup": window.ShowPopupOverlay(); window.HidePopupOverlay(); break;
        }
        Assert.That(Move(), Is.False);
        Assert.That(calls, Is.Empty);
    }
}