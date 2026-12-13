using Hitbench.Resources.DataModels;

namespace Hitbench.Services.Dialogs;

public interface IOHsBeatmapImportDialogService
{
    Task<bool?> ShowWarningAsync(CancellationToken token);
    Task<string?> PickFileAsync(string mapsetDirectory, CancellationToken token);
    Task<IReadOnlyList<OHsBeatmapImportTrack>?> SelectAsync(IReadOnlyList<OHsBeatmapImportTrack> tracks, CancellationToken token);
}
