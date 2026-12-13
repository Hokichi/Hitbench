using CommunityToolkit.Mvvm.Messaging;
using Hitbench.Resources.Messages;

namespace Hitbench.Test.Presentation;

internal sealed class WorkstationErrorRecorder
{
    internal WorkstationErrorRecorder(IMessenger? messenger = null)
    {
        Messenger = messenger ?? new WeakReferenceMessenger();
        Messenger.Register<OHsWorkstationErrorMessage>(this, (_, message) => Messages.Add(message));
    }

    internal IMessenger Messenger { get; }
    internal List<OHsWorkstationErrorMessage> Messages { get; } = [];
}
