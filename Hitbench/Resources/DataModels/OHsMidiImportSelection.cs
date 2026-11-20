namespace Hitbench.Resources.DataModels;

public sealed class OHsMidiImportSelection(OHsMidiImportMode mode, IReadOnlyList<OHsMidiImportTarget> targets)
{
    public OHsMidiImportMode Mode { get; } = mode;
    public IReadOnlyList<OHsMidiImportTarget> Targets { get; } = Array.AsReadOnly(targets.ToArray());
}
