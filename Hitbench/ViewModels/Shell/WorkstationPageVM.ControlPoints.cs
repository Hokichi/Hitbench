using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Hitbench.Core.Entities;
using Hitbench.Services.ProjectHistory;
using Hitbench.Resources.DataModels;
using Hitbench.Resources.Messages;
using Hitbench.Services;

namespace Hitbench.ViewModels.Shell;

public partial class WorkstationPageVM
{
    private IReadOnlyList<int> controlPointTimestamps = Array.Empty<int>();
    public IReadOnlyList<int> ControlPointTimestamps => controlPointTimestamps;
    private readonly Dictionary<ControlPoint, Guid> controlPointIds = new(ReferenceEqualityComparer.Instance);
    private ControlPointsContext? controlPointsContext;
    private ControlPointsSnapshot? controlPointsState;
    public ControlPointsSnapshot? ControlPointsState => controlPointsState;
    private AddControlPointRequestedMessage? pendingControlPointAdd;
    public AddControlPointRequestedMessage? PendingControlPointAdd => pendingControlPointAdd;
    private string? controlPointError;
    public string? ControlPointError => controlPointError;
    private long controlPointsVersion;
    private long controlPointsRevision;
    public bool CanEditControlPoints => controlPointsContext is not null && CanEditTracks &&
        !instrumentBusy && !folderRenamesActive && !importBusy && !removalBusy && !IsNodeEditBusy;
    public bool CanOpenControlPoints => CanEditControlPoints && ControlPointTimestamp() is not null;
    private bool navigatingControlPoints;
    private (TimeSpan Target, TimeSpan Settled)? lastControlPointSeek;

    private TimeSpan? GetAdjacentControlPointTarget(bool forward)
    {
        if (!CanPlay || navigatingControlPoints || Waveform is not { Duration: var duration } || duration <= TimeSpan.Zero) return null;
        var position = Position;
        if (lastControlPointSeek is { } seek && (position == seek.Settled ||
            (position > seek.Settled && position < seek.Target) || (position < seek.Settled && position > seek.Target)))
            position = seek.Target;

        var step = forward ? 1 : -1;
        for (var index = forward ? 0 : controlPointTimestamps.Count - 1;
            index >= 0 && index < controlPointTimestamps.Count; index += step)
        {
            var candidate = TimeSpan.FromMilliseconds(controlPointTimestamps[index]);
            if (candidate >= TimeSpan.Zero && candidate <= duration &&
                (forward ? candidate > position : candidate < position))
                return candidate;
        }
        return null;
    }

    private bool CanNavigateNextControlPoint() => GetAdjacentControlPointTarget(true) is not null;
    private bool CanNavigatePreviousControlPoint() => GetAdjacentControlPointTarget(false) is not null;

    [RelayCommand(CanExecute = nameof(CanNavigateNextControlPoint))]
    private Task NextControlPointAsync() => NavigateControlPointAsync(true);

    [RelayCommand(CanExecute = nameof(CanNavigatePreviousControlPoint))]
    private Task PreviousControlPointAsync() => NavigateControlPointAsync(false);

    private async Task NavigateControlPointAsync(bool forward)
    {
        if (GetAdjacentControlPointTarget(forward) is not { } target) return;
        var generation = loadGeneration;
        navigatingControlPoints = true;
        NotifyControlPointNavigation();
        try
        {
            if (await SeekAndRefreshAsync(target) && !deactivated && loadGeneration == generation)
            {
                lastControlPointSeek = (target, Position);
                messenger?.Send(new OHsWorkstationControlPointNavigatedMessage(PlaybackContextId, generation));
            }
        }
        finally
        {
            navigatingControlPoints = false;
            NotifyControlPointNavigation();
        }
    }

    private void NotifyControlPointNavigation()
    {
        NextControlPointCommand.NotifyCanExecuteChanged();
        PreviousControlPointCommand.NotifyCanExecuteChanged();
    }

    private Guid ControlPointId(ControlPoint point)
    {
        if (!controlPointIds.TryGetValue(point, out var id)) controlPointIds[point] = id = Guid.NewGuid();
        return id;
    }

    private int? ControlPointTimestamp()
    {
        if (Project is null || Waveform is null || !IsInteractionReady) return null;
        var current = playback.Latest.Playback;
        return BeatGridCalculator.GetNearestTimestamp(Project.UninheritedPoints, Subdivision,
            current.IsPlaying ? current.Position.TotalMilliseconds : Position.TotalMilliseconds, Waveform.Duration.TotalMilliseconds);
    }

    private bool IsActiveControlPoints(ControlPointsContext context) => !deactivated &&
        controlPointsContext == context && context.ProjectPath == projectPath && Project is not null;

    private void InitializeControlPoints()
    {
        if (Project is null || projectPath is null || deactivated) return;
        controlPointsContext = new(projectPath, Guid.NewGuid());
        SetProperty(ref pendingControlPointAdd, null, nameof(PendingControlPointAdd));
        SetProperty(ref controlPointError, null, nameof(ControlPointError));
        PublishControlPointsSnapshot();
    }

    private void PublishControlPointsSnapshot()
    {
        if (controlPointsContext is not { } context || !IsActiveControlPoints(context)) return;
        var canAdd = CanOpenControlPoints;
        SetProperty(ref controlPointsState, new ControlPointsSnapshot(context,
            Project!.ControlPoints.OrderBy(p => p.Timestamp).Select(p =>
                new ControlPointSnapshot(ControlPointId(p), p.Timestamp, p.Volume, p.Sampleset, p.IsDisabled, Project.IsOffsetControlPoint(p), p.IsRamp)).ToArray(),
            ++controlPointsVersion, canAdd, canAdd ? null : "Adding control points requires an active project, valid BPM timing, and a song duration.",
            pendingProjectWrites > 0, SaveError, controlPointsRevision, CanEditControlPoints), nameof(ControlPointsState));
        NotifyControlPointCommands();
    }

    private void PublishControlPointTimeline(bool queuePlayback = true)
    {
        audioService.SetControlPoints(Project?.ControlPoints
            .OrderBy(p => p.Timestamp).Select(p => new ControlPointVolumeSnapshot(p.Timestamp, p.Volume, p.IsDisabled, p.IsRamp)).ToArray() ?? []);
        RefreshControlPointTimestamps();
        if (Project?.Tracks.Any(t => t.UsesDefaultSample) == true)
        {
            RefreshDefaultTrackState();
            if (queuePlayback) QueuePlaybackUpdate();
        }
    }

    private void RefreshControlPointTimestamps()
    {
        OnPropertyChanged(nameof(ControlPointCount));
        if (Project is null) lastControlPointSeek = null;
        var timestamps = Project?.ControlPoints.Select(p => p.Timestamp).Distinct().Order().ToArray() ?? [];
        if (controlPointTimestamps.SequenceEqual(timestamps)) return;
        controlPointTimestamps = Array.AsReadOnly(timestamps);
        OnPropertyChanged(nameof(ControlPointTimestamps));
        NotifyControlPointNavigation();
    }

    [RelayCommand(CanExecute = nameof(CanOpenControlPoints))]
    private Task AddControlPointAsync()
    {
        if (!CanOpenControlPoints || controlPointsContext is not { } context || ControlPointTimestamp() is not { } timestamp)
            return Task.CompletedTask;
        SetProperty(ref controlPointError, null, nameof(ControlPointError));
        var predecessor = Project!.ControlPoints.Where(p => p.Timestamp < timestamp).OrderBy(p => p.Timestamp).LastOrDefault();
        SetProperty(ref pendingControlPointAdd, new AddControlPointRequestedMessage(context, Guid.NewGuid(),
            controlPointsRevision, timestamp, predecessor?.Volume ?? 100, predecessor?.Sampleset ?? "Normal"), nameof(PendingControlPointAdd));
        return Task.CompletedTask;
    }

    public Task SettleControlPointsAsync()
    {
        controlPointsContext = null;
        SetProperty(ref pendingControlPointAdd, null, nameof(PendingControlPointAdd));
        SetProperty(ref controlPointsState, null, nameof(ControlPointsState));
        SetProperty(ref controlPointError, null, nameof(ControlPointError));
        // Project load, return, and deactivation already drain the shared save queue at their own boundary.
        NotifyControlPointCommands();
        return Task.CompletedTask;
    }

    private ControlPoint? FindControlPoint(ControlPointsContext context, Guid id) =>
        CanEditControlPoints && IsActiveControlPoints(context)
            ? Project!.ControlPoints.FirstOrDefault(p => ControlPointId(p) == id) : null;

    private void FinishControlPointMutation(bool volumeTimelineChanged, bool queueSave = true)
    {
        controlPointsRevision++;
        SetProperty(ref controlPointError, null, nameof(ControlPointError));
        if (volumeTimelineChanged) PublishControlPointTimeline();
        if (queueSave) QueueSave();
        PublishControlPointsSnapshot();
        ResnapAllSamplesCommand.NotifyCanExecuteChanged();
    }

    private bool CanPlaceControlPoint(ControlPointsContext context, long revision, Guid pointId, int timestamp)
    {
        if (!CanEditControlPoints || !IsActiveControlPoints(context)) return false;
        var error = revision != controlPointsRevision ? "Control points changed. Try again."
            : Waveform is null || timestamp < 0 || timestamp >= Waveform.Duration.TotalMilliseconds
                ? "Choose a position within the song."
            : Project!.ControlPoints.Any(p => ControlPointId(p) != pointId && p.Timestamp == timestamp)
                ? "A control point already exists at this timestamp." : null;
        SetProperty(ref controlPointError, error, nameof(ControlPointError));
        return error is null;
    }

    [RelayCommand]
    private void CommitControlPointAdd(AddControlPointRequestedMessage? request)
    {
        if (request is null || request != pendingControlPointAdd) return;
        SetProperty(ref pendingControlPointAdd, null, nameof(PendingControlPointAdd));
        if (!CanPlaceControlPoint(request.Context, request.ExpectedRevision, request.PointId, request.Timestamp)) return;
        var point = new ControlPoint { Timestamp = request.Timestamp, Volume = request.Volume, Sampleset = request.Sampleset };
        controlPointIds[point] = request.PointId;
        var index = Project!.ControlPoints.Count;
        Project.ControlPoints.Add(point);
        RecordControlPointChange(ControlPointMembership(point, index, added: true));
        FinishControlPointMutation(true);
    }

    private bool CanMoveControlPoint(MoveControlPointRequestedMessage? request) =>
        request is not null && request.ExpectedRevision == controlPointsRevision &&
        FindControlPoint(request.Context, request.PointId) is { } point && !Project!.IsOffsetControlPoint(point);

    [RelayCommand(CanExecute = nameof(CanMoveControlPoint))]
    private void MoveControlPoint(MoveControlPointRequestedMessage? request)
    {
        if (!CanMoveControlPoint(request) || FindControlPoint(request!.Context, request.PointId) is not { } point ||
            point.Timestamp == request.Timestamp ||
            !CanPlaceControlPoint(request.Context, request.ExpectedRevision, request.PointId, request.Timestamp)) return;
        var before = point.Timestamp;
        point.Timestamp = request.Timestamp;
        RecordControlPointChange(ControlPointTimestampChange(point, before, point.Timestamp));
        FinishControlPointMutation(true);
    }

    private bool CanDeleteControlPoint(DeleteControlPointRequestedMessage? request) =>
        request is not null && FindControlPoint(request.Context, request.PointId) is { } point && !Project!.IsOffsetControlPoint(point);

    [RelayCommand(CanExecute = nameof(CanDeleteControlPoint))]
    private void DeleteControlPoint(DeleteControlPointRequestedMessage? request)
    {
        if (!CanDeleteControlPoint(request) || FindControlPoint(request!.Context, request.PointId) is not { } point) return;
        var index = Project!.ControlPoints.IndexOf(point);
        Project.ControlPoints.RemoveAt(index);
        RecordControlPointChange(ControlPointMembership(point, index, added: false));
        FinishControlPointMutation(true);
    }

    private bool CanSetControlPoint(SetControlPointRequestedMessage? request) =>
        request is not null && (request.IsRamp is null || request.ExpectedRevision == controlPointsRevision) && (request.ExpectedRevision is null || request.ExpectedRevision == controlPointsRevision) &&
        FindControlPoint(request.Context, request.PointId) is not null;

    [RelayCommand(CanExecute = nameof(CanSetControlPoint))]
    private void SetControlPoint(SetControlPointRequestedMessage? request)
    {
        if (!CanSetControlPoint(request) || FindControlPoint(request!.Context, request.PointId) is not { } point) return;
        if (request.Volume is { } volume && (volume is < ControlPoint.MinimumEditableVolume or > ControlPoint.MaximumVolume || decimal.Truncate(volume) != volume))
        {
            SetProperty(ref controlPointError, "Enter a whole number from 5 to 100.", nameof(ControlPointError));
            return;
        }
        if (request.Sampleset is { } sampleset && !ControlPoint.SamplesetOptions.Contains(sampleset))
        {
            SetProperty(ref controlPointError, "Choose Normal, Soft, or Drum.", nameof(ControlPointError));
            return;
        }
        var volumeChanged = request.Volume is { } nextVolume && nextVolume != point.Volume;
        var samplesetChanged = request.Sampleset is { } nextSampleset && nextSampleset != point.Sampleset;
        var modeChanged = request.IsRamp is { } mode && mode != point.IsRamp;
        if (!volumeChanged && !samplesetChanged && !modeChanged) return;
        var before = (point.Volume, point.Sampleset, point.IsRamp);
        if (volumeChanged) point.Volume = (int)request.Volume!.Value;
        if (samplesetChanged) point.Sampleset = request.Sampleset!;
        if (modeChanged) point.IsRamp = request.IsRamp!.Value;
        RecordControlPointChange(ValueChange(() => (point.Volume, point.Sampleset, point.IsRamp),
            values => (point.Volume, point.Sampleset, point.IsRamp) = values, before,
            (point.Volume, point.Sampleset, point.IsRamp), controlPoint: true));
        FinishControlPointMutation(volumeChanged || modeChanged);
    }

    private static ProjectHistoryChange ControlPointTimestampChange(ControlPoint point, int before, int after) =>
        ValueChange(() => point.Timestamp, value => point.Timestamp = value, before, after, controlPoint: true);

    private ProjectHistoryChange ControlPointMembership(ControlPoint point, int index, bool added) => new(undo =>
    {
        if (Project?.ControlPoints is not { } points) return null;
        var insert = added != undo;
        if (insert ? points.Contains(point) || index > points.Count : points.IndexOf(point) != index) return null;
        return () =>
        {
            if (insert) points.Insert(index, point);
            else points.RemoveAt(index);
        };
    }, AffectsControlPoints: true);

    private void NotifyControlPointCommands()
    {
        MoveControlPointCommand.NotifyCanExecuteChanged();
        DeleteControlPointCommand.NotifyCanExecuteChanged();
        SetControlPointCommand.NotifyCanExecuteChanged();
        SetControlPointDisabledCommand.NotifyCanExecuteChanged();
        SplitControlPointCommand.NotifyCanExecuteChanged();
    }

    private bool CanSetControlPointDisabled(SetControlPointDisabledRequestedMessage? request) =>
        request is not null && request.ExpectedRevision == controlPointsRevision &&
        FindControlPoint(request.Context, request.PointId) is { } point && point.IsDisabled != request.IsDisabled;

    [RelayCommand(CanExecute = nameof(CanSetControlPointDisabled))]
    private void SetControlPointDisabled(SetControlPointDisabledRequestedMessage? request)
    {
        if (!CanSetControlPointDisabled(request) || FindControlPoint(request!.Context, request.PointId) is not { } point) return;
        var before = point.IsDisabled;
        point.IsDisabled = request.IsDisabled;
        RecordControlPointChange(ValueChange(() => point.IsDisabled, value => point.IsDisabled = value,
            before, point.IsDisabled, controlPoint: true));
        FinishControlPointMutation(true);
    }

    private int? GetControlPointSplitTimestamp(Guid pointId)
    {
        if (!CanOpenControlPoints || Waveform is null || Project is null) return null;
        var point = Project.ControlPoints.FirstOrDefault(p => ControlPointId(p) == pointId);
        if (point is null || Project.ControlPoints.Last(p => p.Timestamp == point.Timestamp) != point) return null;
        var end = Math.Min(Waveform.Duration.TotalMilliseconds,
            Project.ControlPoints.Where(p => p.Timestamp > point.Timestamp).Select(p => (double)p.Timestamp).DefaultIfEmpty(double.PositiveInfinity).Min());
        var playbackState = playback.Latest.Playback;
        var marker = (playbackState.IsPlaying ? playbackState.Position : Position).TotalMilliseconds;
        var rounded = Math.Round(marker, MidpointRounding.AwayFromZero);
        if (!double.IsFinite(rounded) || rounded < 0 || rounded > int.MaxValue || rounded <= point.Timestamp || rounded >= end ||
            Project.ControlPoints.Any(p => p.Timestamp == rounded)) return null;
        return (int)rounded;
    }

    private bool CanSplitControlPoint(SplitControlPointRequestedMessage? request) =>
        request is not null && request.ExpectedRevision == controlPointsRevision &&
        FindControlPoint(request.Context, request.PointId) is not null && GetControlPointSplitTimestamp(request.PointId) is not null;

    [RelayCommand(CanExecute = nameof(CanSplitControlPoint))]
    private void SplitControlPoint(SplitControlPointRequestedMessage? request)
    {
        if (!CanSplitControlPoint(request) || FindControlPoint(request!.Context, request.PointId) is not { } source ||
            GetControlPointSplitTimestamp(request.PointId) is not { } timestamp) return;
        var curve = new ControlPointVolumeTimeline(Project!.ControlPoints.Select(p => new ControlPointVolumeSnapshot(p.Timestamp, p.Volume, p.IsDisabled, p.IsRamp)).ToArray());
        var point = new ControlPoint { Timestamp = timestamp, Volume = source.IsDisabled ? source.Volume : (int)Math.Round(curve.GetVolumeAtTimestamp(timestamp), MidpointRounding.AwayFromZero), Sampleset = source.Sampleset, IsDisabled = source.IsDisabled, IsRamp = source.IsRamp };
        controlPointIds[point] = Guid.NewGuid();
        var index = Project!.ControlPoints.Count;
        Project.ControlPoints.Add(point);
        RecordControlPointChange(ControlPointMembership(point, index, added: true));
        FinishControlPointMutation(true);
    }

    [RelayCommand]
    private void RetryControlPointsSave(RetryControlPointsSaveRequestedMessage? request)
    {
        if (request is not null && CanEditControlPoints && IsActiveControlPoints(request.Context)) QueueSave();
    }
}
