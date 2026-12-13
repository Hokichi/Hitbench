using CommunityToolkit.Mvvm.ComponentModel;

namespace Hitbench.Resources.DataModels;

public sealed partial class OHsBeatmapImportRow(OHsBeatmapImportTrack track) : ObservableObject
{
    [ObservableProperty] private bool isChecked = true;

    internal OHsBeatmapImportTrack Track { get; } = track;
    public string RelativePath => Track.RelativePath;
    public int NodeCount => Track.Timestamps.Count;
}
