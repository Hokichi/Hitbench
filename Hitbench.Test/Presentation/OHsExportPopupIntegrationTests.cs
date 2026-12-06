using CommunityToolkit.Mvvm.Messaging;
using Hitbench.Resources.CustomControls;
using Hitbench.Resources.DataModels;
using Hitbench.Services;
using Hitbench.ViewModels.Popups;
using Hitbench.Views.Popups;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA), NonParallelizable]
public class OHsExportPopupIntegrationTests
{
    [Test]
    public void ExportSettingsResizeKeepsPopupAnchored()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var vm = new OHsExportPopupVM(new(Guid.NewGuid(), "project.json", "map", "audio", "{}",
            new("Hitsounds", 1, ".ogg", ".ogg", false)), new StubOHsExportService(), new StubOHsExportDirectoryLauncher(), new WeakReferenceMessenger(), new OHsExportSessionSettings());
        var popup = new OHsExportPopup(vm, _ => { }) { Left = 350, Top = 240 };
        using var view = new InMemoryView(popup, scheduleLayout: false);
        view.Root.Resources.MergedDictionaries.Add(popup.Resources);
        try
        {
            var options = (Border)popup.FindName("ExportOptions");
            view.UpdateLayout();
            Assert.That(options.ActualHeight, Is.GreaterThan(0));
            var owner = new Rect(100, 50, 1100, 700);
            popup.ApplyWorkArea(owner);
            Assert.That(popup.MaxHeight, Is.EqualTo(owner.Bottom - popup.Top - 24));
            foreach (var expanded in new[] { false, true })
            {
                popup.SetOptionsExpanded(expanded, false);
                view.UpdateLayout();
                var shorter = new Size(600, 200);
                var taller = new Size(600, 420);
                popup.RecenterForSizeChange(expanded ? shorter : taller, expanded ? taller : shorter, owner, true);
                Assert.That(new Point(popup.Left, popup.Top), Is.EqualTo(new Point(350, 240)));
                Assert.That(DependencyPropertyHelper.GetValueSource(popup, Window.TopProperty).IsAnimated, Is.False);
                Assert.That(DependencyPropertyHelper.GetValueSource(options, FrameworkElement.MaxHeightProperty).IsAnimated, Is.False);
                Assert.That(options.ActualHeight, expanded ? Is.GreaterThan(0) : Is.EqualTo(0));
            }

            options.MaxHeight = options.ActualHeight / 2;
            view.UpdateLayout();
            var intermediate = options.ActualHeight;
            popup.SetOptionsExpanded(false, true);
            popup.SetOptionsExpanded(true, true);
            Assert.That(options.MaxHeight, Is.EqualTo(intermediate).Within(0.01));
            popup.SetOptionsExpanded(false, false);
            UiTestPump.Run(Task.Delay(200));
            view.UpdateLayout();
            Assert.That(options.ActualHeight, Is.Zero);
        }
        finally { popup.Detach(); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SuccessfulExportClosesOnlyAfterConfirmationReturns(bool anotherOverlay)
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var shell = MainWindowPopupHostTests.Create();
        if (anotherOverlay) shell.ShowPopupOverlay();
        shell.ShowPopupOverlay();
        var export = new TaskCompletionSource<string>();
        var answer = new TaskCompletionSource<bool>();
        CancellationToken confirmationToken = default;
        var results = new List<bool>();
        var vm = new OHsExportPopupVM(new(Guid.NewGuid(), "project.json", "map", "audio", "{}",
            new("Hitsounds", 1, ".ogg", ".ogg", false)), new StubOHsExportService { Run = (_, _) => export.Task },
            new StubOHsExportDirectoryLauncher(), new WeakReferenceMessenger(), new OHsExportSessionSettings());
        var popup = new OHsExportPopup(vm, accepted =>
        {
            results.Add(accepted);
            shell.HidePopupOverlay();
        }, token =>
        {
            confirmationToken = token;
            return answer.Task;
        });
        try
        {
            var attempt = vm.ExportCommand.ExecuteAsync(null);
            var prompt = popup.HandleExportEscapeAsync(false);
            export.SetResult("Export");
            UiTestPump.Run(attempt);
            Assert.That(confirmationToken.IsCancellationRequested, Is.True);
            Assert.That(results, Is.Empty);
            Assert.That(shell.IsPopupOverlayVisible, Is.True);

            answer.SetResult(true);
            UiTestPump.Run(prompt);
            UiTestPump.Run(popup.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task);
            Assert.That(results, Is.EqualTo(new[] { true }));
            Assert.That(shell.IsPopupOverlayVisible, Is.EqualTo(anotherOverlay));
            if (anotherOverlay) shell.HidePopupOverlay();
            Assert.That(shell.IsPopupOverlayVisible, Is.False);
        }
        finally { popup.Detach(); answer.TrySetResult(false); shell.Close(); }
    }

    [Test]
    public void EscapeAsksOnceAndCancelsOnlyOnConfirmation()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var release = new TaskCompletionSource<string>();
        var answer = new TaskCompletionSource<bool>();
        var promptCount = 0;
        CancellationToken exportToken = default;
        var service = new StubOHsExportService { Run = (_, token) => { exportToken = token; return release.Task; } };
        var vm = new OHsExportPopupVM(new(Guid.NewGuid(), "project.json", "map", "audio", "{}",
            new("Hitsounds", 1, ".ogg", ".ogg", false)), service, new StubOHsExportDirectoryLauncher(), new WeakReferenceMessenger(), new OHsExportSessionSettings());
        var popup = new OHsExportPopup(vm, _ => { }, _ => { promptCount++; return answer.Task; });
        try
        {
            var attempt = vm.ExportCommand.ExecuteAsync(null);
            var first = popup.HandleExportEscapeAsync(false);
            UiTestPump.Run(popup.HandleExportEscapeAsync(true));
            UiTestPump.Run(popup.HandleExportEscapeAsync(false));
            Assert.That(promptCount, Is.EqualTo(1));
            Assert.That(exportToken.IsCancellationRequested, Is.False);
            answer.SetResult(false);
            UiTestPump.Run(first);
            Assert.That(exportToken.IsCancellationRequested, Is.False);
            answer = new TaskCompletionSource<bool>();
            var second = popup.HandleExportEscapeAsync(false);
            answer.SetResult(true);
            UiTestPump.Run(second);
            Assert.That(exportToken.IsCancellationRequested, Is.True);
            release.SetCanceled(exportToken);
            UiTestPump.Run(attempt);
            Assert.That(vm.CanExport, Is.True);
        }
        finally { popup.Detach(); release.TrySetCanceled(); UiTestPump.Run(vm.DeactivateAsync()); }
    }

    [Test]
    public void CompletingAttemptDismissesPendingConfirmation()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var release = new TaskCompletionSource<string>();
        var staleAnswer = new TaskCompletionSource<bool>();
        CancellationToken confirmationToken = default;
        var service = new StubOHsExportService { Run = (_, _) => release.Task };
        var vm = new OHsExportPopupVM(new(Guid.NewGuid(), "project.json", "map", "audio", "{}",
            new("Hitsounds", 1, ".ogg", ".ogg", false)), service, new StubOHsExportDirectoryLauncher(), new WeakReferenceMessenger(), new OHsExportSessionSettings());
        bool? completion = null;
        var popup = new OHsExportPopup(vm, result => completion = result, token => { confirmationToken = token; return staleAnswer.Task; });
        try
        {
            var firstAttempt = vm.ExportCommand.ExecuteAsync(null);
            var prompt = popup.HandleExportEscapeAsync(false);
            release.SetException(new IOException("Could not write output."));
            UiTestPump.Run(firstAttempt);
            Assert.That(confirmationToken.IsCancellationRequested, Is.True);
            Assert.That(completion, Is.Null);
            Assert.That(vm.ExportStatusText, Is.EqualTo("Could not write output."));

            var retry = new TaskCompletionSource<string>();
            CancellationToken retryToken = default;
            service.Run = (_, token) => { retryToken = token; return retry.Task; };
            var secondAttempt = vm.ExportCommand.ExecuteAsync(null);
            staleAnswer.SetResult(true);
            UiTestPump.Run(prompt);
            Assert.That(retryToken.IsCancellationRequested, Is.False);
            retry.SetResult("Export");
            UiTestPump.Run(secondAttempt);
        }
        finally { popup.Detach(); release.TrySetCanceled(); staleAnswer.TrySetCanceled(); }
    }

    [Test]
    public void AssignedControlsBindOptionsValidateAndConfirmWithoutShowingWindow()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var settings = new OHsExportSessionSettings();
        var vm = new OHsExportPopupVM(new(Guid.NewGuid(), "project.json", "map", "audio", "{}", new("Hitsounds", 1, ".ogg", ".ogg", false)), new StubOHsExportService(), new StubOHsExportDirectoryLauncher(), new WeakReferenceMessenger(), settings);
        bool? completion = null; var popup = new OHsExportPopup(vm, accepted => completion = accepted);
        using var source = new InMemoryPresentationSource(); using var view = new InMemoryView(popup, scheduleLayout: false);
        view.Root.Resources.MergedDictionaries.Add(popup.Resources);
        try
        {
            var name = (TextBox)popup.FindName("DiffNameInput");
            var index = (NumericUpDown)popup.FindName("StartingIndexInput");
            var single = (ComboBox)popup.FindName("SingleFormatInput"); var mixed = (ComboBox)popup.FindName("MixedFormatInput");
            var show = (CheckBox)popup.FindName("ShowFilesAfterExportInput"); var export = (BalloonButton)popup.FindName("ExportButton");
            var destination = (SegmentedToggleGroup)popup.FindName("DestinationInput");
            var overwrite = (CheckBox)popup.FindName("OverwriteEverythingInput");
            UiControlContract.AssertStyle<SegmentedToggleGroup>(destination, "OHsExportDestinationGroupStyle");
            UiControlContract.AssertStyle<CheckBox>(overwrite, "OHsExportShowFilesStyle");
            destination.SelectedValue = OHsExportDestination.Beatmap; view.UpdateLayout();
            Assert.That(vm.Destination, Is.EqualTo(OHsExportDestination.Beatmap));
            Assert.That(overwrite.IsEnabled, Is.False);
            destination.SelectedValue = OHsExportDestination.Project; view.UpdateLayout();
            Assert.That(overwrite.IsEnabled, Is.True);
            overwrite.IsChecked = true; Assert.That(vm.OverwriteEverything, Is.True);
            Assert.That(settings.DoesExportOverwrite, Is.True);
            var progress = (ProgressBar)popup.FindName("ExportProgressBar");
            UiControlContract.AssertStyle<TextBox>(name, "OHsExportNameInputStyle"); UiControlContract.AssertStyle<NumericUpDown>(index, "OHsExportIndexInputStyle");
            UiControlContract.AssertStyle<ComboBox>(single, "OHsExportFormatInputStyle"); UiControlContract.AssertStyle<ComboBox>(mixed, "OHsExportFormatInputStyle");
            UiControlContract.AssertStyle<CheckBox>(show, "OHsExportShowFilesStyle"); UiControlContract.AssertStyle<BalloonButton>(export, "OHsBalloonConfirmActionStyle");
            UiControlContract.AssertStyle<ProgressBar>(progress, "OHsExportProgressStyle");
            Assert.That(AutomationProperties.GetName(progress), Is.EqualTo("Export progress"));
            vm.IsBusy = true; vm.ExportProgress = 42; view.UpdateLayout();
            Assert.That(progress.Value, Is.EqualTo(42));
            Assert.That(progress.Visibility, Is.EqualTo(Visibility.Visible));
            Assert.That(show.IsEnabled, Is.False);
            popup.SetOptionsExpanded(true, false);
            view.UpdateLayout();
            var status = (TextBlock)popup.FindName("ExportStatus");
            var options = (Border)popup.FindName("ExportOptions");
            var toggle = (BalloonButton)popup.FindName("OptionsToggle");
            Assert.That(Grid.GetRow(progress), Is.LessThan(Grid.GetRow(status)));
            Assert.That(Grid.GetRow(status), Is.LessThan(Grid.GetRow(options)));
            Assert.That(toggle.ButtonIcon, Is.SameAs(popup.FindResource("AngleUp")));
            Assert.That(single.IsEnabled || mixed.IsEnabled, Is.False);
            vm.IsBusy = false; view.UpdateLayout();
            Assert.That(progress.Visibility, Is.EqualTo(Visibility.Collapsed));
            Assert.That(export.ButtonIcon, Is.SameAs(popup.FindResource("Export")));
            foreach (var control in new FrameworkElement[] { name, index, single, mixed, show, export }) Assert.That(AutomationProperties.GetName(control), Is.Not.Empty);
            name.Text = "../bad"; name.GetBindingExpression(TextBox.TextProperty)!.UpdateSource(); popup.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
            Assert.That(Validation.GetHasError(name), Is.True); Assert.That(vm.CanExport, Is.False);
            name.Text = "Custom"; name.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
            single.SelectedItem = ".wav"; mixed.SelectedItem = ".mp3"; show.IsChecked = true;
            Assert.That(settings.DoesExportShowFolder, Is.True);
            index.Value = 999; popup.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
            Assert.That((vm.DiffName, vm.StartingIndex, vm.SingleFormat, vm.MixedFormat, vm.ShowFilesAfterExport), Is.EqualTo(("Custom", 999, ".wav", ".mp3", true)));
            var editor = (TextBox)index.Template.FindName("PART_TextBox", index);
            Assert.That(editor.IsTabStop, Is.True); editor.Text = "";
            index.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Assert.That(index.HasInputError, Is.True); Assert.That(vm.CanExport, Is.False);
            editor.Text = "999"; index.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Assert.That(vm.CanExport, Is.True);
            popup.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
            Assert.That(completion, Is.True);
        }
        finally { popup.Detach(); UiTestPump.Run(vm.DeactivateAsync()); }
    }
}
