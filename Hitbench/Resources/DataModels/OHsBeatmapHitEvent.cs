namespace Hitbench.Resources.DataModels;

internal readonly record struct OHsBeatmapHitEvent(int Timestamp, int Flags, int NormalSet, int AdditionSet, int Index, string FileName);
