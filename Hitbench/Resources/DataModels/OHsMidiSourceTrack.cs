namespace Hitbench.Resources.DataModels;

public sealed record OHsMidiSourceTrack(int TrackIndex, string? Name, int ExcludedPitchCount, bool HasExcludedPercussion);
