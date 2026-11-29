using CommunityToolkit.Mvvm.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace Hitbench.Resources.DataModels;

public sealed partial class OHsMidiTrackDraft : ObservableValidator
{
    public OHsMidiTrackDraft(OHsMidiSourceTrack source, string sourceName, string? suggestedName)
    {
        Source = source;
        SourceName = sourceName;
        SuggestedName = name = suggestedName ?? sourceName;
        CanSelect = isSelected = suggestedName is not null;
    }

    public OHsMidiSourceTrack Source { get; }
    public int TrackIndex => Source.TrackIndex;
    public string SourceName { get; }
    public string SourceLabel => $"{TrackIndex + 1}. {SourceName}";
    public bool CanSelect { get; }
    public string SuggestedName { get; }
    public string InclusionName => $"Include MIDI track {Source.TrackIndex + 1}: {SourceName}";
    public string NameInputName => $"Import name for track {Source.TrackIndex + 1}: {SourceName}";
    public string ColorInputName => $"Change color for track {Source.TrackIndex + 1}: {SourceName}";

    public string? UnavailableReason => CanSelect ? null : Source.HasExcludedPercussion && Source.ExcludedPitchCount == 0
        ? "Percussion only" : "No importable notes";

    public bool IsSelected
    {
        get => isSelected;
        set => SetProperty(ref isSelected, CanSelect && value);
    }

    private bool isSelected;

    [ObservableProperty]
    [NotifyDataErrorInfo]
    [Required]
    private string name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCustomColor))]
    private string? color;

    public bool HasCustomColor => Color is not null;
}