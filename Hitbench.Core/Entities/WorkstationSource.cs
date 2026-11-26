namespace Hitbench.Core.Entities;

public sealed record WorkstationSource(string BeatmapPath, string AudioPath, ProjectData Project, bool RequiresTimingMigration = false)
{
    public int? SavedTimingOffset { get; init; } = Project.UninheritedPoints.FirstOrDefault()?.Offset;
}
