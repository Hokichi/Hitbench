using System.Windows;
using System.Windows.Threading;
using Hitbench.Core.Entities;
using Hitbench.Resources.CustomControls;
using Hitbench.Resources.DataModels;
using Hitbench.Resources.Helpers;
using Hitbench.ViewModels.Popups;
using Hitbench.Views.Popups;
using Microsoft.Win32;

namespace Hitbench.Services.Dialogs;

public sealed class OHsMidiImportDialogService(Func<Window?> getOwner, Dispatcher dispatcher,
    Func<OHsMidiImportSource, IReadOnlyList<UninheritedPoint>, IReadOnlyCollection<string>, OHsMidiImportPopupVM> create,
    Func<CancellationToken, Task<string?>>? picker = null,
    Func<OHsMidiImportPopupVM, CancellationToken, Task<bool>>? present = null,
    Func<string, string, CancellationToken, Task>? message = null) : IOHsMidiImportDialogService
{
    private async Task<T> OnUiAsync<T>(Func<Task<T>> action, CancellationToken token) =>
        await dispatcher.InvokeAsync(action, DispatcherPriority.Normal, token).Task.Unwrap();

    public Task<string?> PickFileAsync(CancellationToken token) => OnUiAsync(async () =>
    {
        token.ThrowIfCancellationRequested();
        if (picker is not null) { var path = await picker(token); token.ThrowIfCancellationRequested(); return path; }
        var owner = getOwner();
        if (owner?.IsVisible != true) return null;
        var dialog = new OpenFileDialog { Title = "Import MIDI", Filter = "MIDI files (*.mid;*.midi)|*.mid;*.midi", Multiselect = false, CheckFileExists = true };
        var accepted = dialog.ShowDialog(owner) == true;
        token.ThrowIfCancellationRequested(); return accepted ? dialog.FileName : null;
    }, token);

    public Task<OHsMidiImportSelection?> ShowWizardAsync(OHsMidiImportSource source, IReadOnlyList<UninheritedPoint> points,
        IReadOnlyCollection<string> existingNames, CancellationToken token) =>
        OnUiAsync<OHsMidiImportSelection?>(async () =>
        {
            token.ThrowIfCancellationRequested();
            var vm = create(source, points, existingNames);
            bool accepted;
            if (present is not null) accepted = await present(vm, token);
            else
            {
                var owner = getOwner();
                if (owner?.IsVisible != true) return null;
                var popup = new OHsMidiImportPopup(vm) { Owner = owner, FlowDirection = owner.FlowDirection };
                KeyboardNavigationPolicy.SetSuppressTabNavigation(popup, true);
                using var cancel = token.Register(() => dispatcher.BeginInvoke(() => { if (popup.IsVisible) popup.TryComplete(false); }));
                token.ThrowIfCancellationRequested(); accepted = popup.ShowDialog() == true;
            }
            token.ThrowIfCancellationRequested(); return accepted ? vm.GetSelection() : null;
        }, token);

    public Task ShowErrorAsync(string title, string text, CancellationToken token) =>
        dispatcher.InvokeAsync(async () =>
        {
            token.ThrowIfCancellationRequested();
            if (message is not null) await message(title, text, token);
            else if (getOwner() is { IsVisible: true } owner)
            {
                var popup = new OHsMessageBoxPopup(text, title, MessageBoxButton.OK, MessageBoxImage.Error)
                { Owner = owner, FlowDirection = owner.FlowDirection };
                KeyboardNavigationPolicy.SetSuppressTabNavigation(popup, true);
                using var cancel = token.Register(() => dispatcher.BeginInvoke(() => { if (popup.IsVisible) popup.Close(); }));
                token.ThrowIfCancellationRequested();
                popup.ShowDialog();
            }
            token.ThrowIfCancellationRequested();
        }, DispatcherPriority.Normal, token).Task.Unwrap();
}
