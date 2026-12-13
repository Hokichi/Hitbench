using Hitbench.Resources.DataModels;
using Hitbench.Services.Dialogs;

namespace Hitbench.Test.Presentation;

internal sealed class StubOHsBeatmapImportDialogService : IOHsBeatmapImportDialogService
{
    internal List<string> Calls { get; } = [];
    internal Func<CancellationToken, Task<bool?>> Warning { get; set; } = _ => Task.FromResult<bool?>(false);
    internal Func<CancellationToken, Task<string?>> Pick { get; set; } = _ => Task.FromResult<string?>(null);
    internal Func<IReadOnlyList<OHsBeatmapImportTrack>, CancellationToken, Task<IReadOnlyList<OHsBeatmapImportTrack>?>> Select { get; set; } =
        (tracks, _) => Task.FromResult<IReadOnlyList<OHsBeatmapImportTrack>?>(tracks);

    public Task<bool?> ShowWarningAsync(CancellationToken token)
    {
        Calls.Add("warning");
        return Warning(token);
    }

    public Task<string?> PickFileAsync(string mapsetDirectory, CancellationToken token)
    {
        Calls.Add("pick");
        return Pick(token);
    }

    public Task<IReadOnlyList<OHsBeatmapImportTrack>?> SelectAsync(IReadOnlyList<OHsBeatmapImportTrack> tracks, CancellationToken token)
    {
        Calls.Add("select");
        return Select(tracks, token);
    }
}
