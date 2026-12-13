using Hitbench.Core.Enums;

namespace Hitbench.Resources.DataModels;

public sealed record OHsBeatmapImportTrack(
    string RelativePath, string Digest, SampleType SampleType, string Addition, IReadOnlyList<int> Timestamps);
