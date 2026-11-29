using Hitbench.Core.Constants;
using Hitbench.Core.Entities;
using Hitbench.Resources.DataModels;
using Hitbench.Services;
using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Hitbench.Resources.CustomControls;

public sealed partial class PianoRollView : Control
{
    private static readonly DependencyPropertyKey PressedKeyPropertyKey = DependencyProperty.RegisterReadOnly(nameof(PressedKey), typeof(string), typeof(PianoRollView), new PropertyMetadata(null));
    public static readonly DependencyProperty PressedKeyProperty = PressedKeyPropertyKey.DependencyProperty;
    public string? PressedKey => (string?)GetValue(PressedKeyProperty);
    private static readonly DependencyPropertyKey PlaceholderKeyPropertyKey = DependencyProperty.RegisterReadOnly(nameof(PlaceholderKey), typeof(string), typeof(PianoRollView), new PropertyMetadata(null));
    public static readonly DependencyProperty PlaceholderKeyProperty = PlaceholderKeyPropertyKey.DependencyProperty;
    public string? PlaceholderKey => (string?)GetValue(PlaceholderKeyProperty);
    public static readonly RoutedEvent KeyPreviewRequestedEvent = EventManager.RegisterRoutedEvent(nameof(KeyPreviewRequested), RoutingStrategy.Bubble, typeof(EventHandler<InstrumentalKeyPreviewRequestedEventArgs>), typeof(PianoRollView));

    public event EventHandler<InstrumentalKeyPreviewRequestedEventArgs> KeyPreviewRequested { add => AddHandler(KeyPreviewRequestedEvent, value); remove => RemoveHandler(KeyPreviewRequestedEvent, value); }

    internal bool PreviewKeyAt(Point point)
    {
        if (!IsEnabled || point.X < 0 || point.X >= KeyColumnWidth || point.Y < 0 || point.Y >= ActualHeight || LaneHeight <= 0) return false;
        var index = 107 - (int)Math.Floor((point.Y + VerticalOffset) / LaneHeight);
        if (index is < 0 or > 107) return false;
        SetValue(PressedKeyPropertyKey, InstrumentalKeys.GetName(index)); InvalidateContent();
        RaiseEvent(new InstrumentalKeyPreviewRequestedEventArgs(KeyPreviewRequestedEvent, InstrumentalKeys.GetName(index))); return true;
    }

    public static readonly DependencyProperty IsPlaybackMarkerStaticProperty = DependencyProperty.Register(nameof(IsPlaybackMarkerStatic), typeof(bool), typeof(PianoRollView), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    public bool IsPlaybackMarkerStatic { get => (bool)GetValue(IsPlaybackMarkerStaticProperty); set => SetValue(IsPlaybackMarkerStaticProperty, value); }
    public static readonly DependencyProperty HorizontalScrollPaddingProperty = DependencyProperty.Register(nameof(HorizontalScrollPadding), typeof(double), typeof(PianoRollView), new PropertyMetadata(0d));
    public double HorizontalScrollPadding { get => (double)GetValue(HorizontalScrollPaddingProperty); set => SetValue(HorizontalScrollPaddingProperty, value); }
    public static readonly DependencyProperty MinimumHorizontalOffsetProperty = DependencyProperty.Register(nameof(MinimumHorizontalOffset), typeof(double), typeof(PianoRollView), new PropertyMetadata(double.NaN));
    public static readonly DependencyProperty MaximumHorizontalOffsetProperty = DependencyProperty.Register(nameof(MaximumHorizontalOffset), typeof(double), typeof(PianoRollView), new PropertyMetadata(double.NaN));
    public double MinimumHorizontalOffset { get => (double)GetValue(MinimumHorizontalOffsetProperty); set => SetValue(MinimumHorizontalOffsetProperty, value); }
    public double MaximumHorizontalOffset { get => (double)GetValue(MaximumHorizontalOffsetProperty); set => SetValue(MaximumHorizontalOffsetProperty, value); }

    private (double Minimum, double Maximum) HorizontalBounds => double.IsFinite(MinimumHorizontalOffset) && double.IsFinite(MaximumHorizontalOffset) && MinimumHorizontalOffset <= MaximumHorizontalOffset
        ? (MinimumHorizontalOffset, MaximumHorizontalOffset) : Helpers.OHsTimelineViewport.GetHorizontalBounds(ContentWidth, TimeViewportWidth, HorizontalScrollPadding);

    internal bool IsNoteEditable(InstrumentalNoteSnapshot note) => !note.IsReadOnly && note.Timestamp >= 0 && note.Timestamp < Duration.TotalMilliseconds;

    public static readonly DependencyProperty IsAdditionModeProperty = DependencyProperty.Register(nameof(IsAdditionMode), typeof(bool), typeof(PianoRollView), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((PianoRollView)d).CancelInteraction()));
    public bool IsAdditionMode { get => (bool)GetValue(IsAdditionModeProperty); set => SetValue(IsAdditionModeProperty, value); }
    public static readonly DependencyProperty SelectedNoteIdsProperty = DependencyProperty.Register(nameof(SelectedNoteIds), typeof(IReadOnlyList<Guid>), typeof(PianoRollView), new FrameworkPropertyMetadata(Array.Empty<Guid>(), FrameworkPropertyMetadataOptions.AffectsRender));
    public IReadOnlyList<Guid> SelectedNoteIds { get => (IReadOnlyList<Guid>)GetValue(SelectedNoteIdsProperty); set => SetValue(SelectedNoteIdsProperty, value); }
    public static readonly RoutedEvent NoteSelectionRequestedEvent = EventManager.RegisterRoutedEvent(nameof(NoteSelectionRequested), RoutingStrategy.Bubble, typeof(EventHandler<InstrumentalNoteSelectionRequestedEventArgs>), typeof(PianoRollView));

    public event EventHandler<InstrumentalNoteSelectionRequestedEventArgs> NoteSelectionRequested { add => AddHandler(NoteSelectionRequestedEvent, value); remove => RemoveHandler(NoteSelectionRequestedEvent, value); }

    public event Action<TimeSpan>? ClickSeekRequested;

    private ModifierKeys pointerModifiers;
    private Point pointerLast;
    private IReadOnlyList<Guid> gestureIds = [];
    private Point pointerStartOffsets;
    private InstrumentalNoteDrag? noteDrag;
    private bool dragCopy;
    private Rect[] dragGhostBounds = [];
    private (InstrumentalNoteSnapshot[] Notes, bool HasCollision, bool IsUnchanged)? dragTarget;
    private int? placementTimestamp;
    private bool IsNoteDragActive => noteDrag is not null;

    internal IReadOnlyList<InstrumentalNoteSnapshot> DropSilhouetteNotes =>
        dragTarget is { HasCollision: false, IsUnchanged: false } target ? target.Notes : [];

    internal bool IsDragSourceHidden(InstrumentalNoteSnapshot note) =>
        IsNoteDragActive && !dragCopy && IsNoteEditable(note) && gestureIds.Contains(note.Id);

    private void SelectIds(IReadOnlyList<Guid> ids, Guid? anchor)
    {
        var editable = Notes.Where(n => IsNoteEditable(n) && ids.Contains(n.Id)).Select(n => n.Id).ToArray();
        Guid? selectedAnchor = anchor is { } id && editable.Contains(id) ? id : editable.Length > 0 ? editable[0] : null;
        RaiseEvent(new InstrumentalNoteSelectionRequestedEventArgs(NoteSelectionRequestedEvent, editable, selectedAnchor));
    }

    internal void InitializeActiveCell()
    {
        activeKey = Math.Clamp(107 - (int)Math.Floor(VerticalOffset / Math.Max(1, LaneHeight)), 0, 107);
        var visible = ContentWidth > 0 ? HorizontalOffset / ContentWidth * Duration.TotalMilliseconds : 0;
        activeMs = BeatGridCalculator.GetContainingInterval(UninheritedPoints, Subdivision, visible, Duration.TotalMilliseconds)?.StartMilliseconds ?? visible;
    }

    public static readonly DependencyProperty NotesProperty = DependencyProperty.Register(nameof(Notes), typeof(IReadOnlyList<InstrumentalNoteSnapshot>), typeof(PianoRollView), new FrameworkPropertyMetadata(Array.Empty<InstrumentalNoteSnapshot>(), FrameworkPropertyMetadataOptions.AffectsRender, OnGeometryChanged));
    public IReadOnlyList<InstrumentalNoteSnapshot> Notes { get => (IReadOnlyList<InstrumentalNoteSnapshot>)GetValue(NotesProperty); set => SetValue(NotesProperty, value); }
    public static readonly DependencyProperty SelectedNoteIdProperty = DependencyProperty.Register(nameof(SelectedNoteId), typeof(Guid?), typeof(PianoRollView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnGeometryChanged));
    public Guid? SelectedNoteId { get => (Guid?)GetValue(SelectedNoteIdProperty); set => SetValue(SelectedNoteIdProperty, value); }
    public static readonly DependencyProperty UninheritedPointsProperty = DependencyProperty.Register(nameof(UninheritedPoints), typeof(IReadOnlyList<UninheritedPoint>), typeof(PianoRollView), new FrameworkPropertyMetadata(Array.Empty<UninheritedPoint>(), FrameworkPropertyMetadataOptions.AffectsRender, OnGeometryChanged));
    public IReadOnlyList<UninheritedPoint> UninheritedPoints { get => (IReadOnlyList<UninheritedPoint>)GetValue(UninheritedPointsProperty); set => SetValue(UninheritedPointsProperty, value); }
    public static readonly DependencyProperty SubdivisionProperty = DependencyProperty.Register(nameof(Subdivision), typeof(int), typeof(PianoRollView), new FrameworkPropertyMetadata(4, FrameworkPropertyMetadataOptions.AffectsRender, OnGeometryChanged));
    public int Subdivision { get => (int)GetValue(SubdivisionProperty); set => SetValue(SubdivisionProperty, value); }
    public static readonly DependencyProperty DurationProperty = DependencyProperty.Register(nameof(Duration), typeof(TimeSpan), typeof(PianoRollView), new FrameworkPropertyMetadata(TimeSpan.Zero, FrameworkPropertyMetadataOptions.AffectsRender, OnGeometryChanged));
    public TimeSpan Duration { get => (TimeSpan)GetValue(DurationProperty); set => SetValue(DurationProperty, value); }
    public static readonly DependencyProperty PositionProperty = DependencyProperty.Register(nameof(Position), typeof(TimeSpan), typeof(PianoRollView), new FrameworkPropertyMetadata(TimeSpan.Zero, FrameworkPropertyMetadataOptions.AffectsRender, OnGeometryChanged));
    public TimeSpan Position { get => (TimeSpan)GetValue(PositionProperty); set => SetValue(PositionProperty, value); }
    public static readonly DependencyProperty ContentWidthProperty = DependencyProperty.Register(nameof(ContentWidth), typeof(double), typeof(PianoRollView), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender, OnGeometryChanged));
    public double ContentWidth { get => (double)GetValue(ContentWidthProperty); set => SetValue(ContentWidthProperty, value); }
    public static readonly DependencyProperty HorizontalOffsetProperty = DependencyProperty.Register(nameof(HorizontalOffset), typeof(double), typeof(PianoRollView), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender, OnGeometryChanged));
    public double HorizontalOffset { get => (double)GetValue(HorizontalOffsetProperty); set => SetValue(HorizontalOffsetProperty, value); }
    public static readonly DependencyProperty ViewportWidthProperty = DependencyProperty.Register(nameof(ViewportWidth), typeof(double), typeof(PianoRollView), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender, OnGeometryChanged));
    public double ViewportWidth { get => (double)GetValue(ViewportWidthProperty); set => SetValue(ViewportWidthProperty, value); }
    public static readonly DependencyProperty VerticalOffsetProperty = DependencyProperty.Register(nameof(VerticalOffset), typeof(double), typeof(PianoRollView), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender, OnGeometryChanged));
    public double VerticalOffset { get => (double)GetValue(VerticalOffsetProperty); set => SetValue(VerticalOffsetProperty, value); }
    public static readonly DependencyProperty KeyColumnWidthProperty = DependencyProperty.Register(nameof(KeyColumnWidth), typeof(double), typeof(PianoRollView), new FrameworkPropertyMetadata(72d, FrameworkPropertyMetadataOptions.AffectsRender, OnGeometryChanged));
    public double KeyColumnWidth { get => (double)GetValue(KeyColumnWidthProperty); set => SetValue(KeyColumnWidthProperty, value); }

    internal double TimeViewportWidth
    {
        get
        {
            var available = double.IsFinite(KeyColumnWidth) ? Math.Max(0, ActualWidth - KeyColumnWidth) : 0;
            return double.IsFinite(ViewportWidth) && ViewportWidth > 0 ? Math.Min(available, ViewportWidth) : available;
        }
    }

    public static readonly DependencyProperty LaneHeightProperty = DependencyProperty.Register(nameof(LaneHeight), typeof(double), typeof(PianoRollView), new FrameworkPropertyMetadata(36d, FrameworkPropertyMetadataOptions.AffectsRender, OnGeometryChanged));
    public double LaneHeight { get => (double)GetValue(LaneHeightProperty); set => SetValue(LaneHeightProperty, value); }
    public static readonly DependencyProperty ZoomFactorProperty = DependencyProperty.Register(nameof(ZoomFactor), typeof(double), typeof(PianoRollView), new FrameworkPropertyMetadata(32d, FrameworkPropertyMetadataOptions.AffectsRender, OnGeometryChanged));
    public double ZoomFactor { get => (double)GetValue(ZoomFactorProperty); set => SetValue(ZoomFactorProperty, value); }
    public static readonly DependencyProperty CanEditProperty = DependencyProperty.Register(nameof(CanEdit), typeof(bool), typeof(PianoRollView), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender, OnGeometryChanged));
    public bool CanEdit { get => (bool)GetValue(CanEditProperty); set => SetValue(CanEditProperty, value); }
    public static readonly DependencyProperty HoverBrushProperty = DependencyProperty.Register(nameof(HoverBrush), typeof(Brush), typeof(PianoRollView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush? HoverBrush { get => (Brush?)GetValue(HoverBrushProperty); set => SetValue(HoverBrushProperty, value); }
    public static readonly DependencyProperty MarkerBrushProperty = DependencyProperty.Register(nameof(MarkerBrush), typeof(Brush), typeof(PianoRollView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush? MarkerBrush { get => (Brush?)GetValue(MarkerBrushProperty); set => SetValue(MarkerBrushProperty, value); }
    public static readonly DependencyProperty PressedBrushProperty = DependencyProperty.Register(nameof(PressedBrush), typeof(Brush), typeof(PianoRollView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush? PressedBrush { get => (Brush?)GetValue(PressedBrushProperty); set => SetValue(PressedBrushProperty, value); }
    public static readonly DependencyProperty SelectionBrushProperty = DependencyProperty.Register(nameof(SelectionBrush), typeof(Brush), typeof(PianoRollView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush? SelectionBrush { get => (Brush?)GetValue(SelectionBrushProperty); set => SetValue(SelectionBrushProperty, value); }
    public static readonly DependencyProperty SelectionCueBrushProperty = DependencyProperty.Register(nameof(SelectionCueBrush), typeof(Brush), typeof(PianoRollView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush? SelectionCueBrush { get => (Brush?)GetValue(SelectionCueBrushProperty); set => SetValue(SelectionCueBrushProperty, value); }
    public static readonly DependencyProperty FocusBrushProperty = DependencyProperty.Register(nameof(FocusBrush), typeof(Brush), typeof(PianoRollView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush? FocusBrush { get => (Brush?)GetValue(FocusBrushProperty); set => SetValue(FocusBrushProperty, value); }
    public static readonly DependencyProperty PlaybackMarkerBrushProperty = DependencyProperty.Register(nameof(PlaybackMarkerBrush), typeof(Brush), typeof(PianoRollView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush? PlaybackMarkerBrush { get => (Brush?)GetValue(PlaybackMarkerBrushProperty); set => SetValue(PlaybackMarkerBrushProperty, value); }
    public static readonly DependencyProperty NodeBorderBrushProperty = DependencyProperty.Register(nameof(NodeBorderBrush), typeof(Brush), typeof(PianoRollView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush? NodeBorderBrush { get => (Brush?)GetValue(NodeBorderBrushProperty); set => SetValue(NodeBorderBrushProperty, value); }
    public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(nameof(GridBrush), typeof(Brush), typeof(PianoRollView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush? GridBrush { get => (Brush?)GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }
    public static readonly DependencyProperty KeyBrushProperty = DependencyProperty.Register(nameof(KeyBrush), typeof(Brush), typeof(PianoRollView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush? KeyBrush { get => (Brush?)GetValue(KeyBrushProperty); set => SetValue(KeyBrushProperty, value); }
    public static readonly DependencyProperty SharpKeyBrushProperty = DependencyProperty.Register(nameof(SharpKeyBrush), typeof(Brush), typeof(PianoRollView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush? SharpKeyBrush { get => (Brush?)GetValue(SharpKeyBrushProperty); set => SetValue(SharpKeyBrushProperty, value); }
    public static readonly RoutedEvent NoteEditRequestedEvent = EventManager.RegisterRoutedEvent(nameof(NoteEditRequested), RoutingStrategy.Bubble, typeof(EventHandler<InstrumentalNoteEditRequestedEventArgs>), typeof(PianoRollView));

    public event EventHandler<InstrumentalNoteEditRequestedEventArgs> NoteEditRequested { add => AddHandler(NoteEditRequestedEvent, value); remove => RemoveHandler(NoteEditRequestedEvent, value); }

    private int activeKey = 36;
    private double activeMs, grabOffset;
    private Point pointerStart;
    private InstrumentalNoteSnapshot? pressedNote;
    private (string Key, double Time)? hover;
    private bool dragging, pointerInteraction;
    private static readonly DependencyPropertyKey MaximumVerticalOffsetPropertyKey = DependencyProperty.RegisterReadOnly(nameof(MaximumVerticalOffset), typeof(double), typeof(PianoRollView), new FrameworkPropertyMetadata(0d));
    public static readonly DependencyProperty MaximumVerticalOffsetProperty = MaximumVerticalOffsetPropertyKey.DependencyProperty;
    public double MaximumVerticalOffset => (double)GetValue(MaximumVerticalOffsetProperty);
    public string ActiveCell => string.Format(CultureInfo.CurrentCulture, "{0}, {1:0.###} ms", InstrumentalKeys.GetName(activeKey), activeMs);

    public static readonly DependencyProperty TrackColorIndexProperty = DependencyProperty.Register(
        nameof(TrackColorIndex), typeof(int), typeof(PianoRollView), new PropertyMetadata(0, (d, _) => ((PianoRollView)d).RefreshTrackPalette()));

    public int TrackColorIndex { get => (int)GetValue(TrackColorIndexProperty); set => SetValue(TrackColorIndexProperty, value); }
    public static readonly DependencyProperty TrackColorProperty = DependencyProperty.Register(nameof(TrackColor), typeof(string), typeof(PianoRollView), new PropertyMetadata(null, (d, _) => ((PianoRollView)d).RefreshTrackPalette()));
    public string? TrackColor { get => (string?)GetValue(TrackColorProperty); set => SetValue(TrackColorProperty, value); }

    private void RefreshTrackPalette()
    {
        if (TrackColor is not null) SetValue(MarkerBrushProperty, Hitbench.Resources.Helpers.OHsTrackPalette.ResolveBrush(this, TrackColorIndex, TrackColor));
        else SetResourceReference(MarkerBrushProperty, Hitbench.Resources.Helpers.OHsTrackPalette.GetResourceKey(TrackColorIndex));
    }

    public PianoRollView()
    {
        InitializeDrawing(); RefreshTrackPalette();
        Focusable = true; FlowDirection = FlowDirection.LeftToRight;
        Loaded += (_, _) => { SystemParameters.StaticPropertyChanged -= OnSystemChanged; SystemParameters.StaticPropertyChanged += OnSystemChanged; };
        Unloaded += (_, _) => { SystemParameters.StaticPropertyChanged -= OnSystemChanged; CancelInteraction(); };
    }

    private void OnSystemChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    { if (Dispatcher.CheckAccess()) InvalidateContent(); else Dispatcher.BeginInvoke(InvalidateContent); }

    private static void OnGeometryChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var roll = (PianoRollView)d;
        if (e.Property == HorizontalOffsetProperty) return;
        if (e.Property == NotesProperty || e.Property == CanEditProperty || e.Property == DurationProperty ||
            e.Property == ContentWidthProperty || e.Property == LaneHeightProperty || e.Property == KeyColumnWidthProperty ||
            e.Property == ViewportWidthProperty || e.Property == ZoomFactorProperty ||
            e.Property == SubdivisionProperty || e.Property == UninheritedPointsProperty)
            roll.CancelInteraction();
        if (e.Property == LaneHeightProperty || e.Property == VerticalOffsetProperty) roll.OnMaximumChanged();
        if (e.Property == VerticalOffsetProperty) roll.RefreshPointerAfterViewportChange();
        if (e.Property == PositionProperty) roll.UpdateMarker();
        else roll.InvalidateContent();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        OnMaximumChanged();
        RefreshPointerAfterViewportChange();
        InvalidateContent();
    }

    private void OnMaximumChanged()
    { SetValue(MaximumVerticalOffsetPropertyKey, double.IsFinite(LaneHeight) ? Math.Max(0, 108 * LaneHeight - ActualHeight) : 0d); var value = Math.Clamp(VerticalOffset, 0, MaximumVerticalOffset); if (value != VerticalOffset) SetCurrentValue(VerticalOffsetProperty, value); }

    public Rect GetNoteBounds(InstrumentalNoteSnapshot note)
    {
        if (!InstrumentalKeys.TryGetIndex(note.Key, out var index) || !double.IsFinite(LaneHeight) || LaneHeight <= 0) return Rect.Empty;
        var bounds = OHsSampleNodeDrawing.GetBounds(note.Timestamp, Duration, ContentWidth, HorizontalOffset, (107 - index) * LaneHeight - VerticalOffset, LaneHeight, ZoomFactor);
        if (!bounds.IsEmpty) bounds.Offset(KeyColumnWidth, 0); return bounds;
    }

    public InstrumentalNoteSnapshot? FindNoteAt(Point p)
    {
        if (p.X < KeyColumnWidth || p.X >= KeyColumnWidth + TimeViewportWidth || p.Y < 0 || p.Y >= ActualHeight) return null;
        for (var layer = 0; layer < 2; layer++)
            for (var i = Notes.Count - 1; i >= 0; i--)
            {
                var note = Notes[i];
                if (IsNoteEditable(note) && (note.Id == SelectedNoteId) == (layer == 0) && GetNoteBounds(note).Contains(p)) return note;
            }
        return null;
    }

    private bool CellAt(Point p, out string key, out double ms)
    {
        key = ""; ms = 0;
        if (!IsEnabled || !CanEdit || LaneHeight <= 0 || !double.IsFinite(LaneHeight) || ContentWidth <= 0 || Duration <= TimeSpan.Zero || p.X < KeyColumnWidth || p.X >= KeyColumnWidth + TimeViewportWidth || p.Y < 0 || p.Y >= ActualHeight) return false;
        var index = 107 - (int)Math.Floor((p.Y + VerticalOffset) / LaneHeight);
        if (index < 0 || index > 107) return false;
        key = InstrumentalKeys.GetName(index); ms = (p.X - KeyColumnWidth + HorizontalOffset) / ContentWidth * Duration.TotalMilliseconds;
        return double.IsFinite(ms) && ms >= 0 && ms < Duration.TotalMilliseconds;
    }

    private double GridTime(double ms)
    {
        if (UninheritedPoints.Count == 0 || UninheritedPoints.Any(b => b.BPM <= 0)) return ms;
        var radius = 60000d / UninheritedPoints.Min(b => b.BPM) / Math.Max(1, Subdivision);
        var nearest = BeatGridCalculator.GetLines(UninheritedPoints, Subdivision, Math.Max(0, ms - radius), Math.Min(Duration.TotalMilliseconds, ms + radius))
         .OrderBy(l => Math.Abs(l.Milliseconds - ms)).FirstOrDefault();
        return Math.Abs(nearest.Milliseconds - ms) <= .500001 ? nearest.Milliseconds : ms;
    }

    private void Request(InstrumentalNoteEditKind kind, Guid id, string key, double ms)
    {
        if (kind != InstrumentalNoteEditKind.Place && !Notes.Any(n => n.Id == id && IsNoteEditable(n))) return;
        var candidates = SelectedNoteIds.Contains(id) ? SelectedNoteIds : new[] { id };
        var ids = kind == InstrumentalNoteEditKind.Place ? [] : Notes.Where(n => IsNoteEditable(n) && candidates.Contains(n.Id)).Select(n => n.Id).ToArray();
        RaiseEvent(new InstrumentalNoteEditRequestedEventArgs(NoteEditRequestedEvent, kind, id, key, ms, ids));
    }

    public bool HandleEditorKey(Key key, ModifierKeys modifiers, bool repeat)
    {
        if (!IsEnabled || !CanEdit) return false;
        if (repeat && (key is Key.Enter or Key.Delete || modifiers == ModifierKeys.Alt)) return true;
        var selected = Notes.FirstOrDefault(n => n.Id == SelectedNoteId && IsNoteEditable(n));
        if (modifiers == ModifierKeys.Alt && key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            if (selected is null) return true;
            InstrumentalKeys.TryGetIndex(selected.Key, out var pitch);
            if (key is Key.Up or Key.Down)
            { pitch += key == Key.Up ? 1 : -1; if (pitch is >= 0 and < 108) Request(InstrumentalNoteEditKind.Move, selected.Id, InstrumentalKeys.GetName(pitch), selected.Timestamp); }
            else if (BeatGridCalculator.GetAdjacentPosition(UninheritedPoints, Subdivision, TimeSpan.FromMilliseconds(GridTime(selected.Timestamp)), Duration, key == Key.Right) is { } next)
                Request(InstrumentalNoteEditKind.Move, selected.Id, selected.Key, next.TotalMilliseconds);
            return true;
        }
        if (key == Key.Enter && modifiers is ModifierKeys.None or ModifierKeys.Control)
        {
            if (FindActiveCellNote() is { } note)
            {
                if (modifiers == ModifierKeys.Control) ToggleNoteSelection(note.Id);
                else SelectIds([note.Id], note.Id);
            }
            else if (modifiers == ModifierKeys.None)
            {
                if (IsAdditionMode) Request(InstrumentalNoteEditKind.Place, Guid.Empty, InstrumentalKeys.GetName(activeKey), activeMs);
                else SelectIds([], null);
            }
            return true;
        }
        if (modifiers != ModifierKeys.None) return false;
        if (key == Key.Delete) { if (selected is not null) Request(InstrumentalNoteEditKind.Remove, selected.Id, selected.Key, selected.Timestamp); return true; }
        if (key == Key.Up) activeKey = Math.Min(107, activeKey + 1);
        else if (key == Key.Down) activeKey = Math.Max(0, activeKey - 1);
        else if (key is Key.Left or Key.Right) return false;
        else return false;
        RevealActive(); InvalidateContent(); return true;
    }

    internal bool HandleEditorKey(Key key, Key systemKey, ModifierKeys modifiers, bool repeat) =>
        HandleEditorKey(key == Key.System ? systemKey : key, modifiers, repeat);

    private void RevealActive()
    {
        var top = (107 - activeKey) * LaneHeight;
        if (top < VerticalOffset) SetCurrentValue(VerticalOffsetProperty, top);
        else if (top + LaneHeight > VerticalOffset + ActualHeight) SetCurrentValue(VerticalOffsetProperty, Math.Clamp(top + LaneHeight - ActualHeight, 0, MaximumVerticalOffset));
        if (Duration.TotalMilliseconds <= 0 || ContentWidth <= 0) return;
        var x = activeMs / Duration.TotalMilliseconds * ContentWidth;
        var width = TimeViewportWidth;
        if (width <= 0) return;
        if (x < HorizontalOffset || x > HorizontalOffset + width) SetCurrentValue(HorizontalOffsetProperty, Math.Clamp(x - width / 2, HorizontalBounds.Minimum, HorizontalBounds.Maximum));
    }

    public bool CancelInteraction()
    {
        selectionTimer?.Stop();
        var active = pointerInteraction || IsMouseCaptured || PressedKey is not null;
        SetValue(PressedKeyPropertyKey, null);
        pointerInteraction = false;
        pressedNote = null;
        dragging = false;
        hover = null;
        gestureIds = [];
        regionSelection.Clear();
        noteDrag = null;
        dragTarget = null;
        dragGhostBounds = [];
        dragCopy = false;
        if (IsMouseCaptured) ReleaseMouseCapture();
        InvalidateContent();
        return active;
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    { base.OnGotKeyboardFocus(e); if (!pointerInteraction) InitializeActiveCell(); InvalidateContent(); }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e); CancelInteraction();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (HandleEditorKey(e.Key, e.SystemKey, Keyboard.Modifiers, e.IsRepeat)) { e.Handled = true; return; }
        base.OnKeyDown(e);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        HandleDragModifier(e);
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        base.OnPreviewKeyUp(e);
        HandleDragModifier(e);
    }

    private void HandleDragModifier(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (!IsNoteDragActive || key is not (Key.LeftCtrl or Key.RightCtrl)) return;
        UpdateDragModifiers(e.KeyboardDevice.Modifiers);
        e.Handled = true;
    }

    internal void UpdateDragModifiers(ModifierKeys modifiers)
    {
        var copy = modifiers.HasFlag(ModifierKeys.Control);
        if (!IsNoteDragActive || copy == dragCopy) return;
        dragCopy = copy;
        RefreshPointerCell();
        InvalidateContent();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e); if (PreviewKeyAt(e.GetPosition(this))) { if (!CaptureMouse()) CancelInteraction(); e.Handled = true; return; }
        if (!CanEdit) return;
        if (!BeginPointerInteraction(e.GetPosition(this), Keyboard.Modifiers)) return; Focus();
        if (!CaptureMouse()) CancelInteraction();
        e.Handled = true;
    }

    internal bool BeginPointerInteraction(Point p, ModifierKeys modifiers = ModifierKeys.None)
    {
        if (!CellAt(p, out var key, out var ms)) return false;
        pointerInteraction = true;
        pointerModifiers = modifiers;
        pointerStart = pointerLast = p;
        pointerStartOffsets = new Point(HorizontalOffset, VerticalOffset);
        selectionOrigin = SelectionContentPoint(p);
        pressedNote = FindNoteAt(p);
        hover = (key, ms);
        if (pressedNote is { } note)
        {
            gestureIds = SelectedNoteIds.Contains(note.Id) ? SelectedNoteIds : [note.Id];
            InstrumentalKeys.TryGetIndex(note.Key, out activeKey);
            activeMs = GridTime(note.Timestamp);
            grabOffset = ms - note.Timestamp;
        }
        else
        {
            InstrumentalKeys.TryGetIndex(key, out activeKey);
            activeMs = BeatGridCalculator.GetContainingInterval(UninheritedPoints, Subdivision, ms,
                Duration.TotalMilliseconds)?.StartMilliseconds ?? ms;
        }
        InvalidateContent();
        return true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e); UpdatePointerPosition(e.GetPosition(this), Keyboard.Modifiers);
    }

    internal void UpdatePointerPosition(Point p, ModifierKeys modifiers = ModifierKeys.None)
    {
        var copy = modifiers.HasFlag(ModifierKeys.Control);
        if (!double.IsFinite(p.X) || !double.IsFinite(p.Y) ||
            (pointerInteraction && pressedNote is null && copy && !pointerModifiers.HasFlag(ModifierKeys.Control)))
        {
            CancelInteraction();
            return;
        }
        pointerLast = p;
        if (pointerInteraction && !dragging &&
            (Math.Abs(p.X - pointerStart.X) >= SystemParameters.MinimumHorizontalDragDistance ||
             Math.Abs(p.Y - pointerStart.Y) >= SystemParameters.MinimumVerticalDragDistance))
        {
            dragging = true;
            if (pressedNote is { } note) StartNoteDrag(note);
        }
        dragCopy = copy;
        RefreshPointerCell();
        UpdateSelectionScroll();
        InvalidateContent();
    }

    private void StartNoteDrag(InstrumentalNoteSnapshot note)
    {
        noteDrag = InstrumentalNoteDrag.Create(Notes, gestureIds, note.Id, Duration.TotalMilliseconds);
        if (noteDrag is null) return;
        var dx = HorizontalOffset - pointerStartOffsets.X - pointerStart.X;
        var dy = VerticalOffset - pointerStartOffsets.Y - pointerStart.Y;
        dragGhostBounds = noteDrag.Sources.Select(source =>
        {
            var bounds = GetNoteBounds(source);
            if (!bounds.IsEmpty) bounds.Offset(dx, dy);
            return bounds;
        }).ToArray();
    }

    private void RefreshPointerCell()
    {
        hover = CellAt(pointerLast, out var key, out var ms) ? (key, ms) : null;
        dragTarget = hover is not null ? noteDrag?.GetDestination(key, ms - grabOffset,
            UninheritedPoints, Subdivision, dragCopy) : null;
        RefreshRegionSelection();
    }

    private void RefreshPointerAfterViewportChange()
    {
        if (pointerInteraction || hover is not null) RefreshPointerCell();
    }

    private int? GetPlacementTimestamp()
    {
        if (!IsEnabled || !CanEdit || !IsAdditionMode || dragging || pressedNote is not null || hover is not { } cell ||
            BeatGridCalculator.GetContainingInterval(UninheritedPoints, Subdivision, cell.Time,
                Duration.TotalMilliseconds) is not { } interval) return null;
        var timestamp = Math.Round(interval.StartMilliseconds, MidpointRounding.AwayFromZero);
        if (timestamp >= Duration.TotalMilliseconds || timestamp > int.MaxValue ||
            Notes.Any(note => note.Key == cell.Key && (note.Timestamp == timestamp ||
                (IsNoteEditable(note) && GetNoteBounds(note).Contains(pointerLast))))) return null;
        return (int)timestamp;
    }

    private void UpdatePlacementFeedback()
    {
        placementTimestamp = GetPlacementTimestamp();
        var key = placementTimestamp is not null ? hover?.Key : null;
        if (key == PlaceholderKey) return;
        SetValue(PlaceholderKeyPropertyKey, key);
        contentDirty = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (PressedKey is not null) { CancelInteraction(); e.Handled = true; return; }
        if (CompletePointerInteraction(e.GetPosition(this), Keyboard.Modifiers)) e.Handled = true;
    }

    internal bool CompletePointerInteraction(Point point, ModifierKeys modifiers)
    {
        if (!pointerInteraction) return false;
        UpdatePointerPosition(point, modifiers);
        CompletePointerInteraction();
        return true;
    }

    internal bool CompletePointerInteraction()
    {
        if (!pointerInteraction) return false;
        var note = pressedNote;
        var moved = dragging;
        var target = hover;
        var ids = gestureIds;
        var chosen = IsRectangleGesture ? regionSelection.ToArray() : null;
        var toggle = pointerModifiers.HasFlag(ModifierKeys.Control);
        var canPlace = placementTimestamp is not null;
        var drag = noteDrag;
        var validDrop = dragTarget is { IsUnchanged: false };
        var copy = dragCopy;
        var timeOffset = grabOffset;
        var seek = !moved && !IsAdditionMode && !IsPlaybackMarkerStatic && note is null && pointerModifiers == ModifierKeys.None &&
            FindNoteAt(pointerLast) is null && !Notes.Any(item => !IsNoteEditable(item) &&
                (GetNoteBounds(item).Contains(pointerStart) || GetNoteBounds(item).Contains(pointerLast)));
        CancelInteraction();

        if (moved && note is not null)
        {
            if (validDrop && drag is not null && target is { } drop)
                RaiseEvent(new InstrumentalNoteEditRequestedEventArgs(NoteEditRequestedEvent,
                    copy ? InstrumentalNoteEditKind.DragCopy : InstrumentalNoteEditKind.DragMove,
                    note.Id, drop.Key, drop.Time - timeOffset, drag.Sources.Select(source => source.Id).ToArray()));
            return true;
        }
        if (toggle)
        {
            if (note is not null) ToggleNoteSelection(note.Id);
            return true;
        }
        if (moved)
        {
            if (chosen is not null)
                SelectIds(chosen, chosen.Length > 0 ? chosen[0] : null);
            return true;
        }
        if (CanEdit && IsEnabled && target is { } cell)
        {
            if (note is not null) SelectIds(ids, note.Id);
            else if (canPlace) Request(InstrumentalNoteEditKind.Place, Guid.Empty, cell.Key, cell.Time);
            else if (!IsAdditionMode)
            {
                SelectIds([], null);
                if (seek) ClickSeekRequested?.Invoke(TimeSpan.FromMilliseconds(cell.Time));
            }
        }
        return true;
    }

    private void ToggleNoteSelection(Guid noteId) => SelectIds(SelectedNoteIds.Contains(noteId)
        ? SelectedNoteIds.Where(id => id != noteId).ToArray() : [.. SelectedNoteIds, noteId], noteId);

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    { base.OnMouseRightButtonDown(e); if (RemoveNoteAt(e.GetPosition(this))) e.Handled = true; }

    internal bool RemoveNoteAt(Point point)
    {
        if (!CanEdit || FindNoteAt(point) is not { } note) return false;
        RaiseEvent(new InstrumentalNoteEditRequestedEventArgs(NoteEditRequestedEvent, InstrumentalNoteEditKind.Remove, note.Id, note.Key, note.Timestamp, [note.Id])); return true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e); CancelInteraction();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e); if (!IsMouseCaptured) { hover = null; InvalidateContent(); }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    { if (Keyboard.Modifiers != ModifierKeys.None) { base.OnMouseWheel(e); return; } SetCurrentValue(VerticalOffsetProperty, Math.Clamp(VerticalOffset - Math.Sign(e.Delta) * LaneHeight * 3, 0, MaximumVerticalOffset)); e.Handled = true; }

    protected override AutomationPeer OnCreateAutomationPeer() => new PianoRollViewAutomationPeer(this);
}