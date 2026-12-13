using Hitbench.Views.Popups;
using Hitbench.Resources.Helpers;
using Hitbench.Resources.CustomControls;
using Hitbench.Resources.DataModels;
using Hitbench.ViewModels.Popups;
using CommunityToolkit.Mvvm.Messaging;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA)]
[NonParallelizable]
public class WorkstationDrawerEditingTests
{
    [Test]
    public void SampleRenameOpensFromDrawerKeyboardTargetAndCancelClearsDraft()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var files = new StubSampleFileService(["hit.wav"]);
        var vm = new ManageSamplesPopupVM(new("project.json", null, Guid.NewGuid()), files, new(files),
            new StubSampleFileDialogService([]), new StubSampleRemovalDialogService(),
            new WeakReferenceMessenger(), new ImmediateUiScheduler());
        UiTestPump.Run(vm.InitializeAsync(default));
        var drawer = new ManageSamplesDrawer(vm) { Focusable = true };
        var host = new Window { Content = drawer, Width = 850, Height = 600 };
        using var view = new InMemoryView(host);
        using var policy = new WorkstationFocusPolicy(drawer);
        try
        {
            var row = vm.Entries.Single();
            var launched = new TaskCompletionSource();
            var opens = 0;
            drawer.PresentTextEditor = popup =>
            {
                opens++;
                popup.Close();
                launched.TrySetResult();
                return false;
            };
            void Press(Key key) => drawer.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(drawer), 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            for (var i = 0; i < 30 &&
                policy.InteractionTarget is not BalloonMenu { DataContext: SampleManagementEntry }; i++) Press(Key.F6);
            Assert.That(policy.InteractionTarget?.DataContext, Is.SameAs(row));
            Press(Key.Enter);
            UiTestPump.Run(launched.Task);
            Assert.That(opens, Is.EqualTo(1));
            Assert.That(vm.ActiveEdit, Is.Null);
        }
        finally
        {
            UiTestPump.Run(vm.DeactivateAsync());
            host.Close();
        }
    }

    [Test]
    public void MappingFieldOpensFromKeyboardAndPointerWithoutFocusingTheField()
    {
        new VolumeWheelTests().SetUp();
        var creation = OHsKeysMappingTestContext.CreateAsync();
        UiTestPump.Run(creation);
        var context = creation.Result;
        var drawer = new OHsKeysMappingDrawer(context.VM) { Focusable = true };
        var host = new Window { Content = drawer, Width = 800, Height = 500 };
        using var view = new InMemoryView(host);
        using var policy = new WorkstationFocusPolicy(drawer);
        try
        {
            UiTestPump.Run(context.VM.SelectKeyAsync("C5"));
            view.UpdateLayout();
            var mapping = (TextBox)drawer.FindName("MappingInput");
            var opens = 0;
            drawer.PresentTextEditor = popup =>
            {
                opens++;
                popup.Close();
                return false;
            };
            void Press(Key key) => drawer.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(drawer), 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            for (var i = 0; i < 20 && !ReferenceEquals(policy.InteractionTarget, mapping); i++) Press(Key.F6);
            Assert.That(policy.InteractionTarget, Is.SameAs(mapping));
            Press(Key.Enter);
            Assert.That(opens, Is.EqualTo(1));
            mapping.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent });
            Assert.That(opens, Is.EqualTo(2));
            Assert.That(mapping.IsFocused, Is.False);
        }
        finally
        {
            UiTestPump.Run(context.DisposeAsync().AsTask());
            host.Close();
        }
    }

    [Test]
    public void ConfirmationPassesNativeEditorTextAndRejectsDuplicatePendingCommit()
    {
        new VolumeWheelTests().SetUp();
        var pending = new TaskCompletionSource<bool>();
        var drafts = new List<string>();
        var popup = new OHsDrawerTextEditorPopup("Sample filename stem", "kick", draft =>
        {
            drafts.Add(draft);
            return pending.Task;
        });
        try
        {
            var input = (System.Windows.Controls.TextBox)popup.FindName("DraftInput");
            input.SelectAll();
            input.SelectedText = "café";
            var confirm = popup.TryCommitAsync();
            var duplicate = popup.TryCommitAsync();
            UiTestPump.Run(duplicate);
            Assert.That(duplicate.Result, Is.False);
            Assert.That(drafts, Is.EqualTo(new[] { "café" }));
            pending.SetResult(false);
            UiTestPump.Run(confirm);
            Assert.That(confirm.Result, Is.False);
            Assert.That(input.Text, Is.EqualTo("café"));
            Assert.That(input.IsReadOnly, Is.False);
            input.Text = "kick";
        }
        finally
        {
            pending.TrySetResult(false);
            popup.Close();
        }
    }
}
