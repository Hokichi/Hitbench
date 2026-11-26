using System.Windows;
using System.Windows.Threading;
using Hitbench.Services.Dialogs;

namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA)]
public sealed class OHsOffsetResnapDialogServiceTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void CannotConfirmWithoutAVisibleOwner(bool hasOwner)
    {
        var owner = hasOwner ? new Window() : null;
        try
        {
            var service = new OHsOffsetResnapDialogService(() => owner, Dispatcher.CurrentDispatcher);
            var decision = service.ConfirmAsync(-25, 25, CancellationToken.None);
            UiTestPump.Run(decision);
            Assert.That(decision.GetAwaiter().GetResult(), Is.False);
        }
        finally { owner?.Close(); }
    }

    [Test]
    public void CancelledRequestDoesNotResolveAnOwner()
    {
        var service = new OHsOffsetResnapDialogService(
            () => throw new InvalidOperationException("A cancelled request should not resolve the owner."),
            Dispatcher.CurrentDispatcher);
        var decision = service.ConfirmAsync(-25, 25, new CancellationToken(true));

        Assert.That(() => UiTestPump.Run(decision), Throws.InstanceOf<OperationCanceledException>());
    }
}
