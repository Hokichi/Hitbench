using Hitbench.Core.Entities;
using Hitbench.Resources.DataModels;

namespace Hitbench.Services.Dialogs;

public interface IOHsMidiImportDialogService
{
    Task<string?> PickFileAsync(CancellationToken token);
    Task<OHsMidiImportSelection?> ShowWizardAsync(OHsMidiImportSource source, IReadOnlyList<UninheritedPoint> points,
        IReadOnlyCollection<string> existingNames, CancellationToken token);
    Task ShowErrorAsync(string title, string message, CancellationToken token);
}
