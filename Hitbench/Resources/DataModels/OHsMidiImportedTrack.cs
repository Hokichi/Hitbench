namespace Hitbench.Resources.DataModels;

public sealed class OHsMidiImportedTrack(string name, IReadOnlyList<OHsMidiImportedNote> notes, string? color = null)
{
    public string Name { get; } = name;
    public string? Color { get; } = color;
    public IReadOnlyList<OHsMidiImportedNote> Notes { get; } = Array.AsReadOnly(notes.ToArray());
}
