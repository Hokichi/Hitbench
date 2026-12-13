using System.Windows.Threading;
using Hitbench.Core.Enums;
using Hitbench.Resources.DataModels;
using Hitbench.Services.Dialogs;

namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA), NonParallelizable]
public sealed class OHsBeatmapImportDialogServiceTests
{
    [Test]
    public void CancelledPickerAndPresenterReturnNoDraft()
    {
        var service = new OHsBeatmapImportDialogService(UnexpectedOwner, Dispatcher.CurrentDispatcher, tracks => new(tracks),
            picker: (_, _) => Task.FromResult<string?>(null), present: (_, _) => Task.FromResult(false));
        Assert.That(Complete(service.PickFileAsync("", default)), Is.Null);
        Assert.That(Complete(service.ShowWarningAsync(default)), Is.Null);
        Assert.That(Complete(service.SelectAsync([], default)), Is.Null);
    }

    [Test]
    public void PresenterReturnsDraftAndCannotAcceptAfterCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var service = new OHsBeatmapImportDialogService(UnexpectedOwner, Dispatcher.CurrentDispatcher, tracks => new(tracks),
            present: (vm, token) =>
            {
                if (vm.IsWarning) vm.NeverShowAgain = true;
                else vm.Rows[0].IsChecked = false;
                if (token.CanBeCanceled) cancellation.Cancel();
                return Task.FromResult(true);
            });
        OHsBeatmapImportTrack[] tracks = [new("a.wav", "", SampleType.Clap, "Soft", [1003]), new("b.wav", "", SampleType.Normal, "None", [1217])];
        Assert.That(Complete(service.ShowWarningAsync(default)), Is.True);
        Assert.That(Complete(service.SelectAsync(tracks, default)), Is.EqualTo(new[] { tracks[1] }));
        Assert.That(() => Complete(service.SelectAsync(tracks, cancellation.Token)), Throws.InstanceOf<OperationCanceledException>());
    }

    private static System.Windows.Window? UnexpectedOwner() => throw new AssertionException("A substituted operation tried to present native UI.");

    private static T Complete<T>(Task<T> task)
    {
        UiTestPump.Run(task);
        return task.GetAwaiter().GetResult();
    }
}
