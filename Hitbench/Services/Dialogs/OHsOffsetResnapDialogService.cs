using System.Windows;
using System.Windows.Threading;
using Hitbench.Resources.CustomControls;

namespace Hitbench.Services.Dialogs;

public sealed class OHsOffsetResnapDialogService(Func<Window?> getOwner, Dispatcher dispatcher)
    : IOHsOffsetResnapDialogService
{
    public async Task<bool> ConfirmAsync(int savedOffset, int beatmapOffset, CancellationToken token) =>
        await dispatcher.InvokeAsync(() =>
        {
            token.ThrowIfCancellationRequested();
            var owner = getOwner();
            if (owner?.IsVisible != true)
                return false;

            var popup = OHsMessageBoxPopup.CreateOffsetResnapConfirmation(savedOffset, beatmapOffset);
            popup.Owner = owner;
            popup.FlowDirection = owner.FlowDirection;
            using var registration = token.Register(() => dispatcher.BeginInvoke(new Action(() =>
            {
                if (popup.IsVisible)
                    popup.Close();
            })));
            popup.ShowDialog();
            token.ThrowIfCancellationRequested();
            return owner.IsVisible && popup.Result == MessageBoxResult.OK;
        }, DispatcherPriority.Normal, token);
}
