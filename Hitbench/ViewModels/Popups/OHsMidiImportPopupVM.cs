using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Hitbench.Core.Entities;
using Hitbench.Resources.DataModels;
using Hitbench.Services;

namespace Hitbench.ViewModels.Popups;

public sealed partial class OHsMidiImportPopupVM : ObservableObject
{
    private readonly OHsMidiImportSource source;
    private readonly IReadOnlyCollection<string> existingNames;
    private readonly OHsMidiImportMode defaultMode;
    private OHsMidiTrackDraft? colorTrack;
    private string initialColor = "#FFFFFF";

    [ObservableProperty]
    private OHsMidiImportMode selectedMode;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveColorCommand))]
    private string colorDraft = "#FFFFFF";

    public OHsMidiImportStep CurrentStep { get; private set; }
    public IReadOnlyList<OHsMidiTrackDraft> Tracks { get; }
    public IReadOnlyList<OHsMidiImportTarget> ReviewTargets { get; private set; } = [];
    public bool IsTracksStep => CurrentStep == OHsMidiImportStep.Tracks;
    public bool IsConflictsStep => CurrentStep == OHsMidiImportStep.Conflicts;
    public bool IsImportStep => CurrentStep == OHsMidiImportStep.Import;
    public bool CanGoBack => !IsTracksStep && !IsColorPanelOpen;
    public bool CanAdvance => !IsColorPanelOpen && (IsTracksStep ? HasValidTracks :
        Enum.IsDefined(SelectedMode) && (IsConflictsStep || ReviewTargets.Count > 0));
    private bool HasValidTracks => Tracks.Any(track => track.IsSelected) &&
        Tracks.All(track => !track.IsSelected || !string.IsNullOrWhiteSpace(track.Name));
    public bool IsColorPanelOpen => colorTrack is not null;
    public string? ColorTrackName => colorTrack?.Name;
    public string TimingChoice => SelectedMode switch
    {
        OHsMidiImportMode.AsIs => "Import as-is",
        OHsMidiImportMode.ClosestBeat => "Import and resnap to closest beat",
        _ => "Import and resnap to the current BPM"
    };
    public int ExcludedPitchCount => Tracks.Where(track => track.IsSelected).Sum(track => track.Source.ExcludedPitchCount);
    public int ExcludedPercussionCount => Tracks.Count(track => track.IsSelected && track.Source.HasExcludedPercussion);
    public bool HasExclusions => ExcludedPitchCount > 0 || ExcludedPercussionCount > 0;
    public string ExclusionText => string.Format(CultureInfo.CurrentCulture,
        "Import will exclude {0} notes below C1 and {1} percussion parts.", ExcludedPitchCount, ExcludedPercussionCount);
    public bool IsDirty => SelectedMode != defaultMode || Tracks.Any(track =>
        track.CanSelect && (!track.IsSelected || track.Name != track.SuggestedName || track.Color is not null));
    public string MidiBpmText { get; }
    public string ProjectBpmText { get; }
    public string FullTimingText { get; }

    public OHsMidiImportPopupVM(OHsMidiImportSource source, IReadOnlyList<UninheritedPoint> points,
        IReadOnlyCollection<string>? existingNames = null)
    {
        this.source = source;
        this.existingNames = existingNames?.ToArray() ?? [];
        defaultMode = selectedMode = source.HasExplicitTempo ? OHsMidiImportMode.AsIs : OHsMidiImportMode.ProjectBpm;
        var suggestions = source.Parts.Where(part => part.Attacks.Count > 0)
            .Select((part, index) => (part.TrackIndex, Name: OHsMidiImportMapper.GetDefaultName(source, part, index)))
            .GroupBy(part => part.TrackIndex).ToDictionary(group => group.Key, group => group.First().Name);
        Tracks = Array.AsReadOnly(source.Tracks.Select(track => new OHsMidiTrackDraft(track,
            string.IsNullOrWhiteSpace(track.Name) ? "Track" : track.Name.Trim(),
            suggestions.GetValueOrDefault(track.TrackIndex))).ToArray());
        foreach (var track in Tracks)
            track.PropertyChanged += (_, _) => NotifyDraftChanged();

        var culture = CultureInfo.CurrentCulture;
        var tempos = source.Tempos;
        var effectivePoints = points.OrderBy(p => p.Offset).GroupBy(p => p.Offset).Select(g => g.Last()).ToArray();
        MidiBpmText = string.Format(culture, tempos.Count > 1 ? "{0:0.######} BPM …" : "{0:0.######} BPM",
            tempos.Count > 0 ? 60000000m / tempos[0].MicrosecondsPerQuarterNote : 120);
        ProjectBpmText = string.Format(culture, effectivePoints.Length > 1 ? "{0} BPM …" : "{0} BPM", effectivePoints.Length > 0 ? effectivePoints[0].BPM : 0);
        var origin = effectivePoints.Length > 0 ? effectivePoints[0].Offset : 0;
        FullTimingText = string.Format(culture, "MIDI: {0}. Project: {1}.",
            string.Join("; ", tempos.Select(t => string.Format(culture, "{0:0.######} ms: {1:0.######} BPM ({2} μs/quarter)",
                origin + (decimal)t.ElapsedMicrosecondsNumerator / source.TicksPerQuarterNote / 1000, 60000000m / t.MicrosecondsPerQuarterNote, t.MicrosecondsPerQuarterNote))),
            string.Join("; ", effectivePoints.Select(p => string.Format(culture, "{0} ms: {1} BPM", p.Offset, p.BPM))));
    }

    partial void OnSelectedModeChanged(OHsMidiImportMode value)
    {
        OnPropertyChanged(nameof(TimingChoice));
        NotifyDraftChanged();
    }

    public bool OpenColorPanel(int trackIndex, string effectiveDefaultColor)
    {
        if (!IsTracksStep || IsColorPanelOpen) return false;
        var track = Tracks.FirstOrDefault(track => track.TrackIndex == trackIndex && track.IsSelected);
        if (track is null || !RgbColor.TryParse(track.Color ?? effectiveDefaultColor, out var initial)) return false;
        colorTrack = track;
        ColorDraft = initialColor = initial.ToHex();
        NotifyPanelChanged();
        return true;
    }

    private bool CanSaveColor() => IsColorPanelOpen && RgbColor.TryParse(ColorDraft, out _);

    [RelayCommand(CanExecute = nameof(CanSaveColor))]
    private void SaveColor()
    {
        if (colorTrack is null || !RgbColor.TryParse(ColorDraft, out var color)) return;
        if (color.ToHex() != initialColor) colorTrack.Color = color.ToHex();
        CancelColor();
    }

    [RelayCommand]
    private void CancelColor()
    {
        colorTrack = null;
        NotifyPanelChanged();
    }

    private void NotifyPanelChanged()
    {
        OnPropertyChanged(nameof(IsColorPanelOpen));
        OnPropertyChanged(nameof(ColorTrackName));
        OnPropertyChanged(nameof(CanGoBack));
        SaveColorCommand.NotifyCanExecuteChanged();
        BackCommand.NotifyCanExecuteChanged();
        NotifyDraftChanged();
    }

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void Back()
    {
        if (!CanGoBack) return;
        ReviewTargets = [];
        SetStep(IsImportStep ? OHsMidiImportStep.Conflicts : OHsMidiImportStep.Tracks);
    }

    private bool CanNext() => !IsImportStep && CanAdvance;

    [RelayCommand(CanExecute = nameof(CanNext))]
    private void Next()
    {
        if (!CanNext()) return;
        if (IsTracksStep)
        {
            SetStep(OHsMidiImportStep.Conflicts);
            return;
        }

        var choices = Tracks.Where(track => track.IsSelected).ToDictionary(track => track.TrackIndex,
            track => (track.Name == track.SuggestedName ? null : track.Name, track.Color));
        ReviewTargets = new OHsMidiImportMapper().ResolveTargets(source, choices, existingNames);
        SetStep(OHsMidiImportStep.Import);
    }

    private void SetStep(OHsMidiImportStep step)
    {
        CurrentStep = step;
        OnPropertyChanged(nameof(ReviewTargets));
        OnPropertyChanged(nameof(IsTracksStep));
        OnPropertyChanged(nameof(IsConflictsStep));
        OnPropertyChanged(nameof(IsImportStep));
        OnPropertyChanged(nameof(CanGoBack));
        BackCommand.NotifyCanExecuteChanged();
        NotifyDraftChanged();
        OnPropertyChanged(nameof(CurrentStep));
    }

    private void NotifyDraftChanged()
    {
        OnPropertyChanged(nameof(CanAdvance));
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(HasExclusions));
        OnPropertyChanged(nameof(ExclusionText));
        NextCommand.NotifyCanExecuteChanged();
    }

    public OHsMidiImportSelection? GetSelection() => IsImportStep && CanAdvance
        ? new(SelectedMode, ReviewTargets)
        : null;
}
