using Hitbench.Resources.DataModels;
using Hitbench.Services.Dialogs;
using System.Windows.Threading;

namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA), NonParallelizable]
public class OHsMidiImportDialogServiceTests
{
    [Test]
    public void SubstitutedBoundariesNeverNeedNativeOwnerOrWindows()
    {
        var messages = new List<string>();
        var service = new OHsMidiImportDialogService(() => throw new InvalidOperationException("Native owner must not be read"), Dispatcher.CurrentDispatcher,
            (s, p, names) => new(s, p, names), picker: _ => Task.FromResult<string?>("selected.mid"),
            present: (vm, _) =>
            {
                vm.NextCommand.Execute(null);
                vm.SelectedMode = OHsMidiImportMode.ProjectBpm;
                vm.NextCommand.Execute(null);
                return Task.FromResult(true);
            },
            message: (_, text, _) => { messages.Add(text); return Task.CompletedTask; });
        Assert.That(Complete(service.PickFileAsync(default)), Is.EqualTo("selected.mid"));
        Assert.That(Complete(service.ShowWizardAsync(Services.OHsMidiImportMapperTests.Source(),
            [new() { Offset = 0, BPM = 180 }], [], default))?.Mode, Is.EqualTo(OHsMidiImportMode.ProjectBpm));
        UiTestPump.Run(service.ShowErrorAsync("Cannot import MIDI", "broken", default));
        Assert.That(messages.Last(), Is.EqualTo("broken"));
    }

    [Test]
    public void CancellationAfterPresenterCannotAcceptMode()
    {
        using var canceled = new CancellationTokenSource();
        var service = new OHsMidiImportDialogService(() => null, Dispatcher.CurrentDispatcher, (s, p, names) => new(s, p, names),
            present: (_, _) => { canceled.Cancel(); return Task.FromResult(true); });
        Assert.That(() => UiTestPump.Run(service.ShowWizardAsync(Services.OHsMidiImportMapperTests.Source(),
            [new() { Offset = 0, BPM = 180 }], [], canceled.Token)), Throws.InstanceOf<OperationCanceledException>());
    }

    private static T Complete<T>(Task<T> task)
    {
        UiTestPump.Run(task); return task.GetAwaiter().GetResult();
    }
}