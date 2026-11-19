using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Hitbench.Resources.CustomControls;
using Hitbench.Resources.DataModels;
using Hitbench.Services;
using Hitbench.ViewModels.Popups;
using Hitbench.ViewModels.Shell;
using Hitbench.Views.Pages;
using Hitbench.Views.Popups;

namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA), NonParallelizable]
public sealed class InstrumentalDrawerInputTests
{
    [TestCase(InstrumentalNoteEditKind.DragCopy)]
    [TestCase(InstrumentalNoteEditKind.DragMove)]
    public void DrawerRoutesNoteDragThroughInstrumentalTransaction(InstrumentalNoteEditKind kind)
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var context = new InstrumentalTrackContext("project.json", null, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var messenger = new WeakReferenceMessenger();
        var first = new InstrumentalNoteSnapshot(Guid.NewGuid(), "C4", 1000);
        var second = new InstrumentalNoteSnapshot(Guid.NewGuid(), "E4", 1250);
        var vm = new InstrumentalArrangementDrawerVM(InstrumentalArrangementTestContext.Create(
            new(context, "Piano", 100, new Dictionary<string, string>(), [first, second], null, 0),
            [0], [120], TimeSpan.Zero, 4, 32), messenger, new ImmediateUiScheduler());
        var edits = new List<Hitbench.Resources.Messages.ReplaceInstrumentalNotesRequestedMessage>();
        messenger.Register<Hitbench.Resources.Messages.ReplaceInstrumentalNotesRequestedMessage>(edits, (_, message) => edits.Add(message));
        UiTestPump.Run(vm.InitializeAsync(default));
        var drawer = new OHsInstrumentalArrangementDrawer(vm);
        try
        {
            var roll = (PianoRollView)drawer.FindName("PianoRoll");
            roll.RaiseEvent(new InstrumentalNoteEditRequestedEventArgs(PianoRollView.NoteEditRequestedEvent,
                kind, first.Id, "D4", 2000, [first.Id, second.Id]));
            var request = edits.Single();
            var moved = request.DesiredNotes.Where(note => request.AffectedNoteIds.Contains(note.Id)).ToArray();
            Assert.That(moved.Select(note => (note.Key, note.Timestamp)), Is.EqualTo(new[] { ("D4", 2000), ("F#4", 2250) }));
            if (kind == InstrumentalNoteEditKind.DragCopy)
            {
                Assert.That(request.DesiredNotes, Does.Contain(first).And.Contain(second));
                Assert.That(request.AffectedNoteIds, Has.None.EqualTo(first.Id).And.None.EqualTo(second.Id));
            }
            else Assert.That(request.AffectedNoteIds, Is.EqualTo(new[] { first.Id, second.Id }));
        }
        finally
        {
            UiTestPump.Run(vm.DeactivateAsync());
            messenger.UnregisterAll(edits);
        }
    }

    [Test]
    public void MappingHeaderUsesSecondaryActionAndClosesThroughMessageHandoff()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var context = new InstrumentalTrackContext("project.json", null, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var messenger = new WeakReferenceMessenger();
        var vm = new InstrumentalArrangementDrawerVM(InstrumentalArrangementTestContext.Create(
            new(context, "Piano", 100, new Dictionary<string, string>(), [], null, 0), [0], [120], TimeSpan.Zero, 4, 32), messenger, new ImmediateUiScheduler());
        UiTestPump.Run(vm.InitializeAsync(default));
        var drawer = new OHsInstrumentalArrangementDrawer(vm);
        messenger.Register<Hitbench.Resources.Messages.OHsInstrumentalKeysMappingRequestedMessage>(drawer,
            (_, request) => messenger.Send(new Hitbench.Resources.Messages.OHsInstrumentalKeysMappingAcceptedMessage(request.Context)));
        using var view = new InMemoryView(new Window { Content = drawer });
        var toggle = (System.Windows.Controls.Primitives.ToggleButton)drawer.FindName("AutoPlaySwitch");
        UiControlContract.AssertStyle<System.Windows.Controls.Primitives.ToggleButton>(toggle, "OHsArrangementAutoPlaySwitchStyle");
        UiControlContract.AssertTemplate(toggle, "OHsArrangementAutoPlaySwitchTemplate");
        var autoPlayRequests = new List<bool?>();
        messenger.Register<Hitbench.Resources.Messages.OHsInstrumentalTimelineEditRequestedMessage>(autoPlayRequests, (_, m) => autoPlayRequests.Add(m.ShouldInstTracksAutoPlay));
        var toggleProvider = (System.Windows.Automation.Provider.IToggleProvider)System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(toggle).GetPattern(System.Windows.Automation.Peers.PatternInterface.Toggle);
        toggleProvider.Toggle();
        Assert.That(autoPlayRequests, Is.EqualTo(new bool?[] { true }));
        var closed = 0; drawer.CloseRequested += (_, _) => closed++;
        var button = (Hitbench.Resources.CustomControls.BalloonButton)drawer.FindName("KeysMappingButton");
        UiControlContract.AssertStyle<Hitbench.Resources.CustomControls.BalloonButton>(button, "OHsArrangementMappingActionStyle");
        Assert.That(button.Command, Is.SameAs(vm.RequestKeysMappingCommand));
        button.Command.Execute(null);
        Assert.That(closed, Is.EqualTo(1));
        drawer.Detach(); UiTestPump.Run(vm.DeactivateAsync());
    }

    [Test]
    public void PublicViewportBindingAndControlRevealDoNotFeedBack()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var context = new InstrumentalTrackContext("project.json", null, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var vm = new InstrumentalArrangementDrawerVM(InstrumentalArrangementTestContext.Create(new(context, "Piano", 100, new Dictionary<string, string>(), [], null, 0), [0], [120], TimeSpan.Zero, 4, 32), new WeakReferenceMessenger(), new ImmediateUiScheduler());
        var drawer = new OHsInstrumentalArrangementDrawer(vm) { TimelineContentWidth = 2000, TimelineViewportWidth = 200, TimelineHorizontalOffset = 400 };
        var roll = (PianoRollView)drawer.FindName("PianoRoll");
        drawer.Attach(); UiTestPump.Layout(drawer, 500, 350);
        var requests = new List<double>();
        drawer.HorizontalOffsetRequested += value => { requests.Add(value); drawer.TimelineHorizontalOffset = value; };
        try
        {
            Assert.That(roll.ContentWidth, Is.EqualTo(2000)); Assert.That(roll.ViewportWidth, Is.EqualTo(200)); Assert.That(roll.HorizontalOffset, Is.EqualTo(400));
            roll.SetCurrentValue(PianoRollView.HorizontalOffsetProperty, 600d);
            Assert.That(requests, Is.EqualTo(new[] { 600d }));
            drawer.TimelineHorizontalOffset = 700;
            roll.GetBindingExpression(PianoRollView.HorizontalOffsetProperty)!.UpdateTarget();
            Assert.That(requests.Count, Is.EqualTo(1)); Assert.That(roll.HorizontalOffset, Is.EqualTo(700));
            drawer.Detach(); roll.SetCurrentValue(PianoRollView.HorizontalOffsetProperty, 800d);
            Assert.That(requests.Count, Is.EqualTo(1));
            UiControlContract.AssertStyle<PianoRollView>(roll, "BasePianoRollViewStyle");
        }
        finally { drawer.Detach(); UiTestPump.Run(vm.DeactivateAsync()); }
    }
    [Test]
    public void PianoFocusRoutesTransportOnceAndKeepsEditingKeysLocal()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        using var services = App.CreateServices(); var shell = services.GetRequiredService<MainWindow>();
        var previousContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(shell.Dispatcher));
        var audio = new StubWorkstationAudioService();
        var owner = new WorkstationPageVM(new StubWorkstationSourceService(), new MarkerPlaybackCoordinator(audio, Task.Delay), new ImmediateUiScheduler());
        var page = new WorkstationPage(owner);
        UiTestPump.Run(owner.LoadAsync("project.json", default)); owner.AcknowledgePresentationReady(owner.LoadGeneration);
        ((ContentControl)shell.FindName("PageHost")).Content = page;
        var context = new InstrumentalTrackContext("project.json", null, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var vm = new InstrumentalArrangementDrawerVM(InstrumentalArrangementTestContext.Create(new(context, "Piano", 100, new Dictionary<string, string>(), [], null, 0), [0], [120], TimeSpan.Zero, 4, 32), new WeakReferenceMessenger(), new ImmediateUiScheduler());
        var drawer = new OHsInstrumentalArrangementDrawer(vm);
        using var cancel = new CancellationTokenSource();
        var showing = shell.PresentDrawerAsync(drawer, cancel.Token, (_, _) => Task.CompletedTask, true);
        var roll = (PianoRollView)drawer.FindName("PianoRoll");
        try
        {
            var follow = owner.ScrollWithMarker;
            var expansionKeys = ModifierKeys.Control | ModifierKeys.Shift;
            Assert.That(shell.HandleWindowKeyDown(true, Key.Enter, expansionKeys, false, roll), Is.True);
            Assert.That(page.IsPianoRollExpanded, Is.True);
            Assert.That(drawer.IsExpanded, Is.True);
            Assert.That(shell.HandleWindowKeyDown(true, Key.Enter, expansionKeys, true, roll), Is.True);
            Assert.That(page.IsPianoRollExpanded, Is.True);
            Assert.That(shell.HandleWindowKeyDown(true, Key.Enter, expansionKeys, false, roll), Is.True);
            Assert.That(page.IsPianoRollExpanded, Is.False);
            Assert.That(shell.HandleWindowKeyDown(true, Key.F, ModifierKeys.None, false, roll), Is.True);
            Assert.That(owner.ScrollWithMarker, Is.EqualTo(!follow));
            Assert.That(shell.HandleWindowKeyDown(true, Key.F, ModifierKeys.None, true, roll), Is.True);
            Assert.That(owner.ScrollWithMarker, Is.EqualTo(!follow));
            Assert.That(shell.HandleWindowKeyDown(true, Key.F3, ModifierKeys.None, false, roll), Is.False);
            Assert.That(shell.HandleWindowKeyDown(true, Key.F, ModifierKeys.Control, false, roll), Is.False);
            Assert.That(shell.HandleWindowKeyDown(true, Key.F, ModifierKeys.None, false, new TextBox()), Is.False);
            Assert.That(owner.ScrollWithMarker, Is.EqualTo(!follow));
            shell.FlowDirection = FlowDirection.RightToLeft;
            drawer.GetBindingExpression(FrameworkElement.FlowDirectionProperty)!.UpdateTarget();
            Assert.That(drawer.FlowDirection, Is.EqualTo(FlowDirection.RightToLeft));
            Assert.That(shell.HandleWindowKeyDown(true, Key.Space, ModifierKeys.None, false, roll), Is.True);
            UiTestPump.Run(shell.DrawerInputCompletion);
            Assert.That(audio.PlayCalls, Is.EqualTo(1));
            Assert.That(shell.HandleWindowKeyDown(true, Key.Space, ModifierKeys.None, true, roll), Is.True);
            Assert.That(audio.PlayCalls, Is.EqualTo(1));
            Assert.That(shell.HandleWindowKeyDown(true, Key.Left, ModifierKeys.None, false, roll), Is.True);
            UiTestPump.Run(shell.DrawerInputCompletion);
            Assert.That(shell.HandleWindowKeyDown(true, Key.Space, ModifierKeys.None, false, new TextBox()), Is.False);
            owner.IsAdditionMode = false;
            Assert.That(shell.HandleWindowKeyDown(true, Key.D2, ModifierKeys.None, false, roll), Is.True);
            Assert.That(vm.IsAdditionMode, Is.True);
            Assert.That(owner.IsAdditionMode, Is.False);
            drawer.HandleEditorShortcut(Key.Enter, expansionKeys, false, roll);
            Assert.That(page.IsPianoRollExpanded, Is.True);
            cancel.Cancel(); UiTestPump.Run(showing);
            Assert.That(page.IsPianoRollExpanded, Is.False);
            drawer.HandleEditorShortcut(Key.Enter, expansionKeys, false, roll);
            Assert.That(page.IsPianoRollExpanded, Is.False, "Detached drawers must not retain layout event handlers.");
        }
        finally { cancel.Cancel(); UiTestPump.Run(showing); UiTestPump.Run(vm.DeactivateAsync()); UiTestPump.Run(page.DeactivateAsync()); shell.Close(); SynchronizationContext.SetSynchronizationContext(previousContext); }
    }
}
