using Hitbench.Resources.DataModels;

namespace Hitbench.Services.FileSystem;

public interface IOHsBeatmapImportReader
{
    Task<IReadOnlyList<OHsBeatmapImportTrack>> ReadAsync(string path, CancellationToken token);
}
