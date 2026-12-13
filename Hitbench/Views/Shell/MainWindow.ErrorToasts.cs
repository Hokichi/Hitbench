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

    public void Receive(OHsWorkstationErrorMessage message)
    {
        if (!closed && !closeRequested && PageHost.Content is WorkstationPage)
            WorkstationErrorToasts.Enqueue(message);
    }
}
