using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
using Hitbench.Resources.CustomControls;
using Hitbench.Resources.Helpers;
using Hitbench.ViewModels.Shell;

namespace Hitbench.Views.Pages;

public partial class OHsWorkstationToolbar : UserControl
{
    public event Action<bool>? MarkerModeRequested;
    internal event Action? StopDoubleClickRequested;
    private bool stopPointerStarted;
    private WorkstationPageVM? playbackOwner;
    private DispatcherOperation? pendingPulse;
    private bool observingPlayback;

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        var wasStop = stopPointerStarted;
        stopPointerStarted = !e.Handled && e.ClickCount == 1 && Keyboard.Modifiers == ModifierKeys.None &&
            StopButton.IsEnabled && IsWithin(e.OriginalSource as DependencyObject, StopButton);
        if (e.Handled || e.ClickCount != 2 || !wasStop || Keyboard.Modifiers != ModifierKeys.None) return;

        var overStop = StopButton.IsEnabled
            ? IsWithin(e.OriginalSource as DependencyObject, StopButton)
            : StopButton.Command is IAsyncRelayCommand { IsRunning: true } &&
                new Rect(StopButton.RenderSize).Contains(e.GetPosition(StopButton));
        if (!overStop) return;
        e.Handled = true;
        StopDoubleClickRequested?.Invoke();
    }
    internal void RefreshMarkerModeSelection() => MarkerModeGroup.GetBindingExpression(SegmentedToggleGroup.SelectedValueProperty)?.UpdateTarget();
    private void OnMarkerModeSelected(object sender, RoutedEventArgs e)
    {
        if (MarkerModeGroup.SelectedValue is bool value) MarkerModeRequested?.Invoke(value);
    }

    private async void OnPlaybackSpeedSelected(object sender, RoutedEventArgs e)
    {
        if (PlaybackSpeedGroup.SelectedValue is not double speed || DataContext is not WorkstationPageVM owner) return;
        try
        {
            if (owner.SetPlaybackSpeedCommand.CanExecute(speed)) await owner.SetPlaybackSpeedCommand.ExecuteAsync(speed);
        }
        catch (Exception error) { System.Diagnostics.Trace.TraceError("Playback speed input failed: {0}", error); }
        finally
        {
            if (ReferenceEquals(DataContext, owner) && Equals(PlaybackSpeedGroup.SelectedValue, speed))
                PlaybackSpeedGroup.GetBindingExpression(SegmentedToggleGroup.SelectedValueProperty)?.UpdateTarget();
        }
    }

    internal bool IsPlaybackSpeedInputOrigin(DependencyObject? origin) => IsWithin(origin, PlaybackSpeedGroup);

    internal bool HandlePlaybackSpeedKey(Key key, DependencyObject? origin)
    {
        if (!IsPlaybackSpeedInputOrigin(origin) || origin is not SegmentedToggleOption option) return false;
        return key is Key.Space or Key.Enter || PlaybackSpeedGroup.HandleNavigationKey(option, key);
    }

    internal bool FocusSelectedPlaybackSpeed()
    {
        if (!PlaybackSpeedGroup.IsEnabled || !PlaybackSpeedGroup.IsVisible) return false;
        var selected = PlaybackSpeedGroup.Items.OfType<SegmentedToggleOption>().FirstOrDefault(option => option.IsSelected);
        if (selected is null) return false;
        return WorkstationFocusPolicy.SelectTarget(selected);
    }
    private BalloonMenu? activeMenu;
    private static readonly DependencyPropertyKey IsCompactLayoutPropertyKey = DependencyProperty.RegisterReadOnly(nameof(IsCompactLayout), typeof(bool), typeof(OHsWorkstationToolbar), new PropertyMetadata(false));
    public static readonly DependencyProperty IsCompactLayoutProperty = IsCompactLayoutPropertyKey.DependencyProperty;
    public bool IsCompactLayout => (bool)GetValue(IsCompactLayoutProperty);
    public OHsWorkstationToolbar()
    {
        InitializeComponent();
        LayoutUpdated += (_, _) => UpdateToolbarLayout();
        SizeChanged += (_, e) => SetValue(IsCompactLayoutPropertyKey, e.NewSize.Width < 960);
        foreach (var menu in new[] { ProjectActionsButton, OpenFoldersButton, AddMenuButton })
        {
            menu.Expanded += OnMenuExpanded;
            menu.Collapsed += (_, _) => { if (ReferenceEquals(activeMenu, menu)) activeMenu = null; };
        }
        Loaded += (_, _) =>
        {
            if (observingPlayback) return;
            observingPlayback = true;
            SystemParameters.StaticPropertyChanged += OnMotionPolicyChanged;
            ObservePlaybackOwner(DataContext as WorkstationPageVM);
        };
        Unloaded += (_, _) =>
        {
            CloseMenus();
            observingPlayback = false;
            SystemParameters.StaticPropertyChanged -= OnMotionPolicyChanged;
            ObservePlaybackOwner(null);
            stopPointerStarted = false;
        };
        IsEnabledChanged += (_, _) => { if (!IsEnabled) CloseMenus(); };
        DataContextChanged += (_, e) =>
        {
            CloseMenus();
            if (observingPlayback) ObservePlaybackOwner(e.NewValue as WorkstationPageVM);
        };
        PlayPauseButton.PreviewMouseLeftButtonDown += (_, _) => ClearPlaybackPulse();
        PlayPauseButton.IsEnabledChanged += (_, _) => { if (!PlayPauseButton.IsEnabled) ClearPlaybackPulse(); };
    }

    private void ObservePlaybackOwner(WorkstationPageVM? owner)
    {
        if (playbackOwner is not null) playbackOwner.PropertyChanged -= OnPlaybackStateChanged;
        pendingPulse?.Abort();
        ClearPlaybackPulse();
        playbackOwner = owner;
        if (owner is not null) owner.PropertyChanged += OnPlaybackStateChanged;
    }

    private void OnPlaybackStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(WorkstationPageVM.IsPlaying) || sender is not WorkstationPageVM owner) return;
        var isPlaying = owner.IsPlaying;
        pendingPulse?.Abort();
        pendingPulse = Dispatcher.InvokeAsync(() =>
        {
            if (ReferenceEquals(owner, playbackOwner) && owner.IsPlaying == isPlaying)
                PulsePlaybackTransition(isPlaying, SystemParameters.ClientAreaAnimation, SystemParameters.HighContrast);
        }, DispatcherPriority.Background);
    }

    private void OnMotionPolicyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(SystemParameters.ClientAreaAnimation) or nameof(SystemParameters.HighContrast))) return;
        void ApplyPolicy()
        {
            if (!SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast) ClearPlaybackPulse();
        }
        if (Dispatcher.CheckAccess()) ApplyPolicy();
        else Dispatcher.BeginInvoke(ApplyPolicy);
    }

    internal bool PulsePlaybackTransition(bool isPlaying, bool motionEnabled, bool highContrast)
    {
        ClearPlaybackPulse();
        if (!motionEnabled || highContrast || !PlayPauseButton.IsEnabled || PlayPauseButton.IsPressed) return false;
        var pulse = new DoubleAnimation(isPlaying ? .94 : .97, 1, TimeSpan.FromMilliseconds(160))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
        PlayPauseButton.BeginAnimation(OpacityProperty, pulse);
        return true;
    }

    private void ClearPlaybackPulse() => PlayPauseButton.BeginAnimation(OpacityProperty, null);
    internal bool AreActionsWrapped { get; private set; }
    private void UpdateToolbarLayout()
    {
        if (ToolbarLayoutRoot.ActualWidth <= 0) return;
        foreach (var action in new BalloonControl[] { AddMenuButton, ManageSamplesButton, ProjectActionsButton, ExportButton })
            action.SetCurrentValue(BalloonControl.ShouldShowTextProperty, !IsCompactLayout && !(ReferenceEquals(action, ManageSamplesButton) && DataContext is Hitbench.ViewModels.Shell.WorkstationPageVM { IsSamplesOpen: true }));
        var wrapped = TransportGroup.DesiredSize.Width + ActionGroup.DesiredSize.Width +
            (double)FindResource("Space.2") > ToolbarLayoutRoot.ActualWidth;
        if (wrapped == AreActionsWrapped) return;
        AreActionsWrapped = wrapped;
        ActionGroup.Margin = wrapped ? new Thickness(0, 8, 0, 0) : new Thickness(0);
        Grid.SetRow(ActionGroup, wrapped ? 1 : 0);
        Grid.SetColumn(ActionGroup, wrapped ? 0 : 2);
        Grid.SetColumnSpan(ActionGroup, wrapped ? 3 : 1);
        Grid.SetColumnSpan(TransportGroup, wrapped ? 3 : 1);
    }

    private void OnMenuExpanded(object? sender, EventArgs e)
    {
        if (sender is not BalloonMenu menu || ReferenceEquals(activeMenu, menu)) return;
        activeMenu?.CloseMenu();
        activeMenu = menu;
    }
    public void CloseMenus()
    {
        foreach (var menu in new[] { ProjectActionsButton, OpenFoldersButton, AddMenuButton }) menu.CloseMenu();
        activeMenu = null;
    }
    public OHsWorkstationFooter Footer => FooterControls;
    public static readonly DependencyProperty IsShortLayoutProperty = DependencyProperty.Register(nameof(IsShortLayout), typeof(bool), typeof(OHsWorkstationToolbar));
    public bool IsShortLayout { get => (bool)GetValue(IsShortLayoutProperty); set => SetValue(IsShortLayoutProperty, value); }
    public bool IsCollapseActionOrigin(DependencyObject? origin) => IsWithin(origin, ProjectActionsButton) ||
        ProjectActionsButton.Options.Any(item => IsWithin(origin, item));
    private static bool IsWithin(DependencyObject? origin, DependencyObject owner)
    {
        for (var current = origin; current is not null; current = current is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D ? System.Windows.Media.VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current))
            if (ReferenceEquals(current, owner)) return true;
        return false;
    }
    public bool FocusCollapseAction()
    {
        return WorkstationFocusPolicy.SelectTarget(ProjectActionsButton);
    }

}
