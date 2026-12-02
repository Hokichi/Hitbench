namespace Hitbench.Resources.DataModels;

public sealed record MappingConflictOptionRow(string Key, MappingConflictChoice? Existing, MappingConflictChoice? Incoming, bool IsFirstForKey);