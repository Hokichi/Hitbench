using Hitbench.Resources.DataModels;
using Hitbench.Services.FileSystem;

namespace Hitbench.Test.Presentation;

internal sealed class StubOHsBeatmapImportReader(Func<string, CancellationToken, Task<IReadOnlyList<OHsBeatmapImportTrack>>> read)
    : IOHsBeatmapImportReader
{
    public Task<IReadOnlyList<OHsBeatmapImportTrack>> ReadAsync(string path, CancellationToken token) => read(path, token);
}
