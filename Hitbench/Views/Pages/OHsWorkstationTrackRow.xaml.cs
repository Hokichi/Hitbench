using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.ComponentModel;
using Hitbench.ViewModels.Shell;
using Hitbench.Resources.CustomControls;
using Hitbench.Resources.DataModels;
using Hitbench.Core.Entities;
using Track = Hitbench.Core.Entities.Track;

namespace Hitbench.Views.Pages;

public partial class OHsWorkstationTrackRow : UserControl
{
    private static readonly DependencyPropertyKey IsDefaultUnavailablePropertyKey = DependencyProperty.RegisterReadOnly(nameof(IsDefaultUnavailable), typeof(bool), typeof(OHsWorkstationTrackRow), new PropertyMetadata(false));
    public static readonly DependencyProperty IsDefaultUnavailableProperty = IsDefaultUnavailablePropertyKey.DependencyProperty;
    public bool IsDefaultUnavailable => (bool)GetValue(IsDefaultUnavailableProperty);
    private static readonly DependencyPropertyKey IsDefaultSampleAvailablePropertyKey = DependencyProperty.RegisterReadOnly(nameof(IsDefaultSampleAvailable), typeof(bool), typeof(OHsWorkstationTrackRow), new PropertyMetadata(false));
    public static readonly DependencyProperty IsDefaultSampleAvailableProperty = IsDefaultSampleAvailablePropertyKey.DependencyProperty;
    public bool IsDefaultSampleAvailable => (bool)GetValue(IsDefaultSampleAvailableProperty);
    private static readonly DependencyPropertyKey CanOperateTrackPropertyKey = DependencyProperty.RegisterReadOnly(nameof(CanOperateTrack), typeof(bool), typeof(OHsWorkstationTrackRow), new PropertyMetadata(false));
    public static readonly DependencyProperty CanOperateTrackProperty = CanOperateTrackPropertyKey.DependencyProperty;
    public bool CanOperateTrack => (bool)GetValue(CanOperateTrackProperty);

    public static readonly DependencyProperty TrackSideColumnWidthProperty = DependencyProperty.Register(
        nameof(TrackSideColumnWidth), typeof(GridLength), typeof(OHsWorkstationTrackRow), new PropertyMetadata(new GridLength(240)));
    public GridLength TrackSideColumnWidth { get => (GridLength)GetValue(TrackSideColumnWidthProperty); set => SetValue(TrackSideColumnWidthProperty, value); }

    private WorkstationPageVM viewModel => ViewModel!;
    private WorkstationPageVM? subscribedViewModel;
    public OHsWorkstationTrackRow()
    {
        InitializeComponent();
        RefreshTrackPalette();
        PreviewMouseRightButtonDown += (_, e) => { if (IsTrackConfigurationOrigin(e.OriginalSource as DependencyObject)) e.Handled = true; };
        PreviewMouseRightButtonUp += (_, e) => { if (TryOpenTrackConfiguration(e.OriginalSource as DependencyObject)) e.Handled = true; };
        PreviewKeyDown += (_, e) =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (TryOpenTrackConfigurationFromKey(key, Keyboard.Modifiers, e.OriginalSource as DependencyObject))
                e.Handled = true;
        };
        ((ObjectDataProvider)Resources["OHsWorkstationTrackRowSource"]).ObjectInstance = this;
        Loaded += (_, _) => { if (IsTrackDragPreview) return; UseTouchTargets = Tablet.TabletDevices.Cast<TabletDevice>().Any(device => device.Type == TabletDeviceType.Touch); Subscribe(); RefreshPresentation(); if (FindVisualChild<StackPanel>(this, "TrackLeftControls") is { } controls) UpdateTrackHeightMinimum(controls); };
        Unloaded += (_, _) => { if (IsTrackDragPreview) return; InvalidateSampleConfiguration(); if (Track is {} track) { ViewModel?.CancelTrackRename(track); ViewModel?.CancelTrackAppearance(track); } Unsubscribe(); };
    }
    public static readonly DependencyProperty UseTouchTargetsProperty = DependencyProperty.Register(nameof(UseTouchTargets), typeof(bool), typeof(OHsWorkstationTrackRow), new PropertyMetadata(false));
    public bool UseTouchTargets { get => (bool)GetValue(UseTouchTargetsProperty); set => SetValue(UseTouchTargetsProperty, value); }
    private bool IsTrackConfigurationOrigin(DependencyObject? origin)
    {
        if (IsTrackDragPreview || ViewModel?.CanConfigureTrack(Track) != true) return false;
        for (var current = origin; current is not null; current = current is Visual
                 ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current))
        {
            if (current is BeatGridView or ComboBox or SegmentedToggleOption || current is TextBox { IsReadOnly: false })
                return false;
            if (current is FrameworkElement { Name: "TrackLeftControls" })
                return true;
            if (ReferenceEquals(current, this))
                return ReferenceEquals(origin, this);
        }
        return false;
    }

    private bool TryOpenTrackConfiguration(DependencyObject? origin) =>
        IsTrackConfigurationOrigin(origin) && OpenSampleConfiguration();

    internal bool TryOpenTrackConfigurationFromKey(Key key, ModifierKeys modifiers, DependencyObject? origin) =>
        (key == Key.Apps || key == Key.F10 && modifiers == ModifierKeys.Shift) && TryOpenTrackConfiguration(origin);

    public static readonly DependencyProperty TrackProperty = DependencyProperty.Register(nameof(Track), typeof(Track), typeof(OHsWorkstationTrackRow), new PropertyMetadata(null, OnTrackChanged));
    public Track? Track { get => (Track?)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(nameof(ViewModel), typeof(WorkstationPageVM), typeof(OHsWorkstationTrackRow), new PropertyMetadata(null, OnOwnerChanged));
    public WorkstationPageVM? ViewModel { get => (WorkstationPageVM?)GetValue(ViewModelProperty); set => SetValue(ViewModelProperty, value); }
    public bool IsTrackDragPreview { get; internal init; }
    private void Subscribe()
    {
        if (IsTrackDragPreview) return;
        if (ReferenceEquals(subscribedViewModel, ViewModel)) return;
        Unsubscribe();
        subscribedViewModel = ViewModel;
        if (subscribedViewModel is not null) subscribedViewModel.PropertyChanged += OnPresentationChanged;
    }
    private void Unsubscribe()
    {
        if (subscribedViewModel is not null) subscribedViewModel.PropertyChanged -= OnPresentationChanged;
        subscribedViewModel = null;
    }
    private void OnPresentationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (configurationToken is { } token && configurationOwner?.OwnsSampleConfiguration(token) != true) InvalidateSampleConfiguration();
        if (e.PropertyName is nameof(WorkstationPageVM.SampleFiles) or nameof(WorkstationPageVM.SamplesRevision)
            or nameof(WorkstationPageVM.TrackAuditionRevision) or nameof(WorkstationPageVM.TrackPresentationRevision)
            or nameof(WorkstationPageVM.RenamingTrack) or nameof(WorkstationPageVM.TrackNameDraft)
            or nameof(WorkstationPageVM.IsTrackRenamePending) or nameof(WorkstationPageVM.CanPlaceSamples) or nameof(WorkstationPageVM.CanEditTracks)) RefreshPresentation();
    }
    public static readonly DependencyProperty TrackColorIndexProperty = DependencyProperty.Register(
        nameof(TrackColorIndex), typeof(int), typeof(OHsWorkstationTrackRow), new PropertyMetadata(0, (d, _) => ((OHsWorkstationTrackRow)d).RefreshTrackPalette()));
    public int TrackColorIndex { get => (int)GetValue(TrackColorIndexProperty); set => SetValue(TrackColorIndexProperty, value); }
    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(OHsWorkstationTrackRow),
        new PropertyMetadata(null, (source, _) => ((OHsWorkstationTrackRow)source).RefreshConfiguredAppearance()));
    public Brush? TrackBrush => (Brush?)GetValue(TrackBrushProperty);
    private void RefreshTrackPalette()
    {
        if (Track?.Color is {} color)
            SetValue(TrackBrushProperty,Hitbench.Resources.Helpers.OHsTrackPalette.ResolveBrush(this,TrackColorIndex,color));
        else SetResourceReference(TrackBrushProperty,Hitbench.Resources.Helpers.OHsTrackPalette.GetResourceKey(TrackColorIndex));
    }

    public BeatGridView? SampleTimeline => FindVisualChild<BeatGridView>(this);
    public void PrepareDrawing() => SampleTimeline?.PrepareDrawing();
    public void RefreshPresentation()
    {
        if (viewModel is null) return;
        if (Track is {} current)
        {
            SetValue(IsInstrumentalTrackPropertyKey, current is InstrumentalTrack);
            SetValue(IsDefaultSampleAvailablePropertyKey, viewModel.IsDefaultSampleAvailable(current));
            SetValue(IsDefaultUnavailablePropertyKey, current.UsesDefaultSample && !IsDefaultSampleAvailable);
            SetValue(CanOperateTrackPropertyKey, viewModel.CanPlaceSamples && viewModel.CanInteractWithTrack(current));
            SetCurrentValue(TrackColorIndexProperty, viewModel.Tracks.IndexOf(current));
            RefreshTrackPalette();
            if (!IsTrackCollapsed && current.IsCollapsed &&
                HasExpandedControlFocus(Hitbench.Resources.Helpers.WorkstationFocusPolicy.FindPolicy(this)?.InteractionTarget ??
                    Keyboard.FocusedElement as DependencyObject ?? FocusManager.GetFocusedElement(FocusManager.GetFocusScope(this)) as DependencyObject) &&
                FindVisualChild<OHsTrackIdentityButton>(this) is { } identity)
                Hitbench.Resources.Helpers.WorkstationFocusPolicy.SelectTarget(identity);
            IsTrackCollapsed = current.IsCollapsed; CurrentTrackExtent = viewModel.GetTrackExtent(current);
            IsTrackMuted = current.IsTrackMuted; IsTrackSoloed = current.IsTrackSoloed;
            IsRenaming = ReferenceEquals(viewModel.RenamingTrack, current);
            SetCurrentValue(TrackNameDraftProperty, IsRenaming ? viewModel.TrackNameDraft : viewModel.GetConfiguredTrackDisplayName(current));
        }
        RefreshSampleSelectors(this);
        RefreshSampleConfigurationSelectors();
        RefreshConfiguredAppearance();
        RefreshTrackAuditionControls(this);
        RefreshTrackSamplePresentation();
        if (trackVolumeSlider is { } slider && volumeGestureTrack is null)
            OnVolumeSliderLoaded(slider, new RoutedEventArgs());
    }
    public IInputElement? GetRemovalFocusTarget() => FindVisualChild<OHsTrackIdentityButton>(this);
    public bool HasExpandedControlFocus(DependencyObject? origin)
    {
        var expanded = false;
        for (var current = origin; current is not null; current = current is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current))
        {
            if (ReferenceEquals(current, this)) return expanded;
            if (current is FrameworkElement { Name: "VolumeSlider" or "TrackMuteToggle" or "TrackSoloToggle" }) expanded = true;
        }
        return false;
    }
    public static readonly DependencyProperty TimelineContentWidthProperty = DependencyProperty.Register(nameof(TimelineContentWidth), typeof(double), typeof(OHsWorkstationTrackRow), new PropertyMetadata(0d));
    public double TimelineContentWidth { get => (double)GetValue(TimelineContentWidthProperty); set => SetValue(TimelineContentWidthProperty, value); }
    public static readonly DependencyProperty TimelineViewportWidthProperty = DependencyProperty.Register(nameof(TimelineViewportWidth), typeof(double), typeof(OHsWorkstationTrackRow), new PropertyMetadata(0d));
    public double TimelineViewportWidth { get => (double)GetValue(TimelineViewportWidthProperty); set => SetValue(TimelineViewportWidthProperty, value); }
    public static readonly DependencyProperty TimelineHorizontalOffsetProperty = DependencyProperty.Register(nameof(TimelineHorizontalOffset), typeof(double), typeof(OHsWorkstationTrackRow), new PropertyMetadata(0d));
    public double TimelineHorizontalOffset { get => (double)GetValue(TimelineHorizontalOffsetProperty); set => SetValue(TimelineHorizontalOffsetProperty, value); }
    private static T? FindAncestor<T>(DependencyObject? value) where T : DependencyObject
    {
        for (var current = value; current is not null; current = VisualTreeHelper.GetParent(current)) if (current is T match) return match;
        return null;
    }
    private static T? FindVisualChild<T>(DependencyObject root, string? name = null) where T : DependencyObject
    {
        if (root is T match && (name is null || root is FrameworkElement e && e.Name == name)) return match;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (FindVisualChild<T>(VisualTreeHelper.GetChild(root, i), name) is { } found) return found;
        return null;
    }
    private void OnSampleSelectorLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is ComboBox { Name: "TrackSampleFileSelector", DataContext: Track track } selector)
        {
            selector.Tag = true;
            var saved = track.SelectedSampleFileName;
            selector.SelectedItem = viewModel.TrackSampleChoices.FirstOrDefault(choice => track.UsesDefaultSample ? choice.IsDefault : !choice.IsDefault && string.Equals(choice.FileName, saved, StringComparison.OrdinalIgnoreCase));
            selector.Tag = false;
            UpdateMissingSampleCue(selector, track);
        }
    }

    private void OnTrackControlDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (ViewModel is null) return;
        if (sender is ToggleButton toggle) { OnTrackAuditionLoaded(toggle, new RoutedEventArgs()); return; }
        if (sender is ComboBox { Name: "TrackSampleFileSelector" } selector) OnSampleSelectorLoaded(selector, new RoutedEventArgs());
        else if (sender is SegmentedToggleGroup metadata) OnTrackMetadataSelectorLoaded(metadata, new RoutedEventArgs());
        else if (sender is Slider slider) OnVolumeSliderLoaded(slider, new RoutedEventArgs());
    }

    private void RefreshSampleSelectors(DependencyObject root)
    {
        if (root is ComboBox { Name: "TrackSampleFileSelector", DataContext: Track _ } selector)
        {
            OnSampleSelectorLoaded(selector, new RoutedEventArgs());
            return;
        }
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            RefreshSampleSelectors(VisualTreeHelper.GetChild(root, index));
    }

    private void OnSampleSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox selector && (selector.IsLoaded || IsSampleConfigurationOpen) && selector.Tag is not true && selector.DataContext is Track track)
        {
            if (selector.SelectedItem is OHsTrackSampleChoice choice)
            {
                if (choice.IsDefault) viewModel.SelectDefaultSample(track);
                else if (choice.FileName is { } fileName) viewModel.SelectSample(track, fileName);
                OnSampleSelectorLoaded(selector, new RoutedEventArgs());
            }
            UpdateMissingSampleCue(selector, track);
        }
    }

    private void OnTrackMetadataSelectorLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not SegmentedToggleGroup selector) return;
        var track = selector.DataContext as Track;
        selector.SetCurrentValue(SegmentedToggleGroup.SelectedValueProperty,
            ReferenceEquals(selector, TrackSampleTypeSelector) ? (object?)track?.SampleType : track?.Addition);
    }

    private void OnTrackMetadataSelectionChanged(object sender, RoutedEventArgs e)
    {
        if (sender is not SegmentedToggleGroup { IsEnabled: true, DataContext: Track track } selector ||
            !IsSampleConfigurationOpen || !ReferenceEquals(track, Track) || ViewModel is not { } owner) return;

        if (ReferenceEquals(selector, TrackSampleTypeSelector) && selector.SelectedValue is Hitbench.Core.Enums.SampleType type)
            owner.SetTrackSampleType(track, type);
        else if (ReferenceEquals(selector, TrackAdditionSelector) && selector.SelectedValue is string addition)
            owner.SetTrackAddition(track, addition);

        OnTrackMetadataSelectorLoaded(selector, e);
        e.Handled = true;
    }

    private Slider? trackVolumeSlider;
    private Track? volumeGestureTrack;
    private WorkstationPageVM? volumeGestureOwner;

    private void OnVolumeSliderLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Slider slider || slider.DataContext is not Track track) return;
        if (!ReferenceEquals(trackVolumeSlider, slider))
        {
            if (trackVolumeSlider is { } previous)
            {
                FinishVolumeGesture(commit: false);
                previous.RemoveHandler(Thumb.DragStartedEvent, new DragStartedEventHandler(OnVolumeDragStarted));
                previous.RemoveHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(OnVolumeDragCompleted));
                previous.PreviewKeyDown -= OnVolumeKeyDown;
                previous.PreviewKeyUp -= OnVolumeKeyUp;
                previous.LostKeyboardFocus -= OnVolumeFocusLost;
                previous.Unloaded -= OnVolumeUnloaded;
            }
            trackVolumeSlider = slider;
            slider.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler(OnVolumeDragStarted), true);
            slider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(OnVolumeDragCompleted), true);
            slider.PreviewKeyDown += OnVolumeKeyDown;
            slider.PreviewKeyUp += OnVolumeKeyUp;
            slider.LostKeyboardFocus += OnVolumeFocusLost;
            slider.Unloaded += OnVolumeUnloaded;
        }
        if (volumeGestureTrack is not null && !ReferenceEquals(volumeGestureTrack, track))
            FinishVolumeGesture(commit: false);
        slider.Tag = true;
        slider.SetCurrentValue(Slider.ValueProperty, (double)track.Volume);
        slider.Tag = false;
    }

    private void OnVolumeDragStarted(object sender, DragStartedEventArgs e) => StartVolumeGesture(sender);
    private void OnVolumeDragCompleted(object sender, DragCompletedEventArgs e) => FinishVolumeGesture(!e.Canceled);
    private void OnVolumeFocusLost(object sender, KeyboardFocusChangedEventArgs e) => FinishVolumeGesture(commit: true);
    private void OnVolumeUnloaded(object sender, RoutedEventArgs e) => FinishVolumeGesture(commit: false);

    private static bool IsVolumeKey(Key key) => key is Key.Left or Key.Right or Key.Up or Key.Down or
        Key.PageUp or Key.PageDown or Key.Home or Key.End;

    private void OnVolumeKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && volumeGestureTrack is not null)
        {
            FinishVolumeGesture(commit: false);
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.None && IsVolumeKey(e.Key))
            StartVolumeGesture(sender);
    }

    private void OnVolumeKeyUp(object sender, KeyEventArgs e)
    {
        if (IsVolumeKey(e.Key)) FinishVolumeGesture(commit: true);
    }

    private void StartVolumeGesture(object sender)
    {
        if (volumeGestureTrack is not null || sender is not Slider { DataContext: Track track } ||
            ViewModel is not { } owner || !owner.BeginTrackVolumeEdit(track)) return;
        volumeGestureTrack = track;
        volumeGestureOwner = owner;
    }

    private void FinishVolumeGesture(bool commit)
    {
        if (volumeGestureTrack is not { } track) return;
        var owner = volumeGestureOwner;
        volumeGestureTrack = null;
        volumeGestureOwner = null;
        owner?.EndTrackVolumeEdit(track, commit);
    }

    private void OnVolumeValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (sender is Slider slider && slider.IsLoaded && slider.Tag is not true && slider.DataContext is Track track)
            viewModel.SetTrackVolume(track, (int)Math.Round(e.NewValue));
    }

    private void OnSamplePlacementRequested(object sender, SamplePlacementRequestedEventArgs e)
    {
        if (sender is BeatGridView { DataContext: Track track })
            viewModel.PlaceSample(track, e.LeftBoundaryMilliseconds);
        e.Handled = true;
    }

    private void OnSampleRemovalRequested(object sender, SampleRemovalRequestedEventArgs e)
    {
        if (sender is BeatGridView { DataContext: Track track })
            viewModel.RemoveSample(track, e.Sample);
        e.Handled = true;
    }

    private void UpdateMissingSampleCue(ComboBox selector, Track track)
    {
        RefreshTrackSamplePresentation();
        if (trackVolumeSlider is { } slider && volumeGestureTrack is null)
            OnVolumeSliderLoaded(slider, new RoutedEventArgs());
    }

    private void OnTrackAuditionLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { DataContext: Track track } toggle) return;
        toggle.Tag = true;
        toggle.SetCurrentValue(ToggleButton.IsCheckedProperty, toggle.Name == "TrackMuteToggle"
            ? viewModel.IsTrackMuted(track) : viewModel.IsTrackSoloed(track));
        toggle.Tag = false;
    }

    private void OnTrackAuditionChanged(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { IsLoaded: true, DataContext: Track track } toggle || toggle.Tag is true) return;
        if (toggle.Name == "TrackMuteToggle") viewModel.SetTrackMuted(track, toggle.IsChecked is true);
        else if (toggle.Name == "TrackSoloToggle") viewModel.SetTrackSoloed(track, toggle.IsChecked is true);
        OnTrackAuditionLoaded(toggle, new RoutedEventArgs());
    }

    private void RefreshTrackAuditionControls(DependencyObject root)
    {
        if (root is ToggleButton { Name: "TrackMuteToggle" or "TrackSoloToggle" } toggle)
            OnTrackAuditionLoaded(toggle, new RoutedEventArgs());
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            RefreshTrackAuditionControls(VisualTreeHelper.GetChild(root, i));
    }

    private void OnTrackControlStackLoaded(object sender, RoutedEventArgs e) => UpdateTrackHeightMinimum(sender);
    private void OnTrackControlStackSizeChanged(object sender, SizeChangedEventArgs e) => UpdateTrackHeightMinimum(sender);

    private void UpdateTrackHeightMinimum(object sender)
    {
        if (IsTrackDragPreview || viewModel is null || sender is not StackPanel stack) return;
        var row=FindAncestor<Grid>(stack);
        if(row is null)return;
        var left = FindVisualChild<StackPanel>(row, "TrackLeftControls");
        if (left is null) return;
        // Measure controls independently of the timeline's current extent, including touch target growth.
        left.Measure(new Size(left.ActualWidth, double.PositiveInfinity));
        if (Track is { } track) viewModel.SetTrackMinimumExtent(track, track.IsCollapsed,
            left.DesiredSize.Height);
    }

    private void OnTrackGridHostLoaded(object sender, RoutedEventArgs e) => RefreshTrackSamplePresentation();
    private void OnTrackGridHostDataContextChanged(object sender, DependencyPropertyChangedEventArgs e) => RefreshTrackSamplePresentation();
    private void RefreshTrackSamplePresentation() => RefreshTrackSamplePresentation(this);
    private void RefreshTrackSamplePresentation(DependencyObject root)
    {
        if (root is Grid { Name: "TrackGridHost", DataContext: Track track } host)
        {
            var state = viewModel.GetSampleAvailability(track); host.Tag = state;
            var content = FindVisualChild<Grid>(host, "TrackGridContent");
            if (content is not null) content.IsEnabled = state == TrackSampleAvailability.Available;
            return;
        }
        for (var i=0;i<VisualTreeHelper.GetChildrenCount(root);i++) RefreshTrackSamplePresentation(VisualTreeHelper.GetChild(root,i));
    }    private void OnSampleSelectionRequested(object sender, SampleSelectionRequestedEventArgs e)
    {
        if (sender is BeatGridView { DataContext: Track track }) viewModel.SelectNode(track, e.Sample, false);
        e.Handled = true;
    }    private static readonly DependencyPropertyKey IsTrackCollapsedPropertyKey = DependencyProperty.RegisterReadOnly(nameof(IsTrackCollapsed), typeof(bool), typeof(OHsWorkstationTrackRow), new PropertyMetadata(false));
    public static readonly DependencyProperty IsTrackCollapsedProperty = IsTrackCollapsedPropertyKey.DependencyProperty;
    public bool IsTrackCollapsed { get => (bool)GetValue(IsTrackCollapsedProperty); private set => SetValue(IsTrackCollapsedPropertyKey, value); }
    private static readonly DependencyPropertyKey IsTrackMutedPropertyKey = DependencyProperty.RegisterReadOnly(nameof(IsTrackMuted), typeof(bool), typeof(OHsWorkstationTrackRow), new PropertyMetadata(false));
    public static readonly DependencyProperty IsTrackMutedProperty = IsTrackMutedPropertyKey.DependencyProperty;
    public bool IsTrackMuted { get => (bool)GetValue(IsTrackMutedProperty); private set => SetValue(IsTrackMutedPropertyKey, value); }
    private static readonly DependencyPropertyKey IsTrackSoloedPropertyKey = DependencyProperty.RegisterReadOnly(nameof(IsTrackSoloed), typeof(bool), typeof(OHsWorkstationTrackRow), new PropertyMetadata(false));
    public static readonly DependencyProperty IsTrackSoloedProperty = IsTrackSoloedPropertyKey.DependencyProperty;
    public bool IsTrackSoloed { get => (bool)GetValue(IsTrackSoloedProperty); private set => SetValue(IsTrackSoloedPropertyKey, value); }
    private static readonly DependencyPropertyKey IsRenamingPropertyKey = DependencyProperty.RegisterReadOnly(nameof(IsRenaming), typeof(bool), typeof(OHsWorkstationTrackRow), new PropertyMetadata(false));
    public static readonly DependencyProperty IsRenamingProperty = IsRenamingPropertyKey.DependencyProperty;
    public bool IsRenaming { get => (bool)GetValue(IsRenamingProperty); private set => SetValue(IsRenamingPropertyKey, value); }
    private static readonly DependencyPropertyKey CurrentTrackExtentPropertyKey = DependencyProperty.RegisterReadOnly(nameof(CurrentTrackExtent), typeof(double), typeof(OHsWorkstationTrackRow), new PropertyMetadata(36d));
    public static readonly DependencyProperty CurrentTrackExtentProperty = CurrentTrackExtentPropertyKey.DependencyProperty;
    public double CurrentTrackExtent { get => (double)GetValue(CurrentTrackExtentProperty); private set => SetValue(CurrentTrackExtentPropertyKey, value); }
    public static readonly DependencyProperty TrackNameDraftProperty = DependencyProperty.Register(nameof(TrackNameDraft), typeof(string), typeof(OHsWorkstationTrackRow), new PropertyMetadata("", (d,e) => { var row = (OHsWorkstationTrackRow)d; if (row.IsRenaming && ReferenceEquals(row.ViewModel?.RenamingTrack, row.Track)) row.ViewModel!.TrackNameDraft = (string)e.NewValue; }));
    public string TrackNameDraft { get => (string)GetValue(TrackNameDraftProperty); set => SetValue(TrackNameDraftProperty, value); }
    private static void OnTrackChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var row = (OHsWorkstationTrackRow)d;
        row.InvalidateSampleConfiguration();
        if (!row.IsTrackDragPreview && e.OldValue is Track old) row.ViewModel?.CancelTrackRename(old);
        if (!row.IsTrackDragPreview && e.OldValue is Track previous) row.ViewModel?.CancelTrackAppearance(previous);
        row.RefreshPresentation();
    }
    private static void OnOwnerChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var row = (OHsWorkstationTrackRow)d;
        row.InvalidateSampleConfiguration();
        if (!row.IsTrackDragPreview && e.OldValue is WorkstationPageVM old && row.Track is {} track) old.CancelTrackRename(track);
        if (!row.IsTrackDragPreview && e.OldValue is WorkstationPageVM previousOwner && row.Track is { } previousTrack) previousOwner.CancelTrackAppearance(previousTrack);
        row.Subscribe(); row.RefreshPresentation();
    }

    private static readonly DependencyPropertyKey IsInstrumentalTrackPropertyKey = DependencyProperty.RegisterReadOnly(nameof(IsInstrumentalTrack), typeof(bool), typeof(OHsWorkstationTrackRow), new PropertyMetadata(false));
    public static readonly DependencyProperty IsInstrumentalTrackProperty = IsInstrumentalTrackPropertyKey.DependencyProperty;
    public bool IsInstrumentalTrack => (bool)GetValue(IsInstrumentalTrackProperty);

}
