using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Hitbench.Resources.DataModels;
using Hitbench.ViewModels.Popups;
using Hitbench.Views.Popups;
using Microsoft.Win32;

namespace Hitbench.Services.Dialogs;

public sealed class OHsBeatmapImportDialogService(Func<Window?> getOwner, Dispatcher dispatcher,
    Func<IReadOnlyList<OHsBeatmapImportTrack>?, OHsBeatmapImportPopupVM> create,
    Func<string, CancellationToken, Task<string?>>? picker = null,
    Func<OHsBeatmapImportPopupVM, CancellationToken, Task<bool>>? present = null) : IOHsBeatmapImportDialogService
{
    public async Task<bool?> ShowWarningAsync(CancellationToken token) =>
        (await PresentAsync(null, token))?.NeverShowAgain;

    public async Task<IReadOnlyList<OHsBeatmapImportTrack>?> SelectAsync(IReadOnlyList<OHsBeatmapImportTrack> tracks,
        CancellationToken token) => (await PresentAsync(tracks, token))?.GetSelection();

    public Task<string?> PickFileAsync(string mapsetDirectory, CancellationToken token) => OnUiAsync<string?>(async () =>
    {
        token.ThrowIfCancellationRequested();
        string? path;
        if (picker is not null) path = await picker(mapsetDirectory, token);
        else
        {
            if (getOwner() is not { IsVisible: true } owner) return null;
            var dialog = new OpenFileDialog
            {
                Title = "Import Beatmap",
                Filter = "osu! beatmaps (*.osu)|*.osu",
                Multiselect = false,
                CheckFileExists = true,
                InitialDirectory = Directory.Exists(mapsetDirectory) ? mapsetDirectory : ""
            };
            path = dialog.ShowDialog(owner) == true ? dialog.FileName : null;
        }
        token.ThrowIfCancellationRequested();
        return path;
    }, token);

    private Task<OHsBeatmapImportPopupVM?> PresentAsync(IReadOnlyList<OHsBeatmapImportTrack>? tracks,
        CancellationToken token) => OnUiAsync<OHsBeatmapImportPopupVM?>(async () =>
    {
        token.ThrowIfCancellationRequested();
        var vm = create(tracks);
        var accepted = present is not null ? await present(vm, token) : ShowModal(vm, token);
        token.ThrowIfCancellationRequested();
        return accepted && vm.CanConfirm ? vm : null;
    }, token);

    private bool ShowModal(OHsBeatmapImportPopupVM vm, CancellationToken token)
    {
        if (getOwner() is not { IsVisible: true } owner) return false;
        var focus = FocusManager.GetFocusedElement(owner);
        var popup = new OHsBeatmapImportPopup(vm) { Owner = owner, FlowDirection = owner.FlowDirection, Language = owner.Language };
        using var registration = token.Register(() => dispatcher.BeginInvoke(() =>
        {
            if (popup.IsVisible) popup.TryComplete(false);
        }));
        token.ThrowIfCancellationRequested();
        try { return popup.ShowDialog() == true; }
        finally
        {
            if (owner.IsActive && focus is UIElement { IsVisible: true, IsEnabled: true } target)
                target.Focus();
        }
    }

    private Task<T> OnUiAsync<T>(Func<Task<T>> action, CancellationToken token) =>
        dispatcher.InvokeAsync(action, DispatcherPriority.Normal, token).Task.Unwrap();
}
