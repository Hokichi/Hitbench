using CommunityToolkit.Mvvm.Messaging;
using Hitbench.Resources.Messages;
using Hitbench.Views.Pages;

namespace Hitbench;

public partial class MainWindow : IRecipient<OHsWorkstationErrorMessage>
{
    internal void ShowWorkstationError(string summary, string? detail = null)
    {
        if (!closed) WorkstationErrorToasts.Enqueue(new(summary, detail));
    }

    private void ReportContextError(bool fromWorkstation, string summary, Exception error)
    {
        if (closed) return;
        if (fromWorkstation) ShowWorkstationError(summary, error.Message);
        else reportError(error.Message);
    }

    public void Receive(OHsWorkstationErrorMessage message)
    {
        if (!closed && !closeRequested && PageHost.Content is WorkstationPage)
            WorkstationErrorToasts.Enqueue(message);
    }
}
