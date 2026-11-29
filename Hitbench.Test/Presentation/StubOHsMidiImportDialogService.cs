using Hitbench.Core.Entities;
using Hitbench.Resources.DataModels;
using Hitbench.Services.Dialogs;
using Hitbench.ViewModels.Popups;

namespace Hitbench.Test.Presentation;

public sealed class StubOHsMidiImportDialogService : IOHsMidiImportDialogService
{
    public string? Path { get; set; } = "song.mid";
    public OHsMidiImportMode? Mode { get; set; }
    public bool CancelWizard { get; set; }
    public int WizardCalls { get; private set; }
    public OHsMidiImportMode? DefaultMode { get; private set; }
    public bool SawExclusions { get; private set; }
    public Action<OHsMidiImportPopupVM>? EditDraft { get; set; }
    public Func<CancellationToken, Task<OHsMidiImportMode?>>? Choose { get; set; }
    public List<(string Title, string Message)> Errors { get; } = [];

    public Task<string?> PickFileAsync(CancellationToken token) => Task.FromResult(Path);

    public async Task<OHsMidiImportSelection?> ShowWizardAsync(OHsMidiImportSource source, IReadOnlyList<UninheritedPoint> points,
        IReadOnlyCollection<string> existingNames, CancellationToken token)
    {
        WizardCalls++;
        var wizard = new OHsMidiImportPopupVM(source, points, existingNames);
        DefaultMode = wizard.SelectedMode;
        EditDraft?.Invoke(wizard);
        wizard.NextCommand.Execute(null);
        SawExclusions = wizard.HasExclusions;
        if (CancelWizard) return null;
        var mode = Choose is null ? Mode ?? wizard.SelectedMode : await Choose(token);
        if (mode is null) return null;
        wizard.SelectedMode = mode.Value;
        wizard.NextCommand.Execute(null);
        return wizard.GetSelection();
    }

    public Task ShowErrorAsync(string title, string message, CancellationToken token)
    {
        Errors.Add((title, message)); return Task.CompletedTask;
    }
}