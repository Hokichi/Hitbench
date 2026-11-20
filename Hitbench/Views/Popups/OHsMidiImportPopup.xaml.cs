using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Hitbench.Resources.CustomControls;
using Hitbench.Resources.DataModels;
using Hitbench.Resources.Helpers;
using Hitbench.Services.Ui;
using Hitbench.ViewModels.Popups;

namespace Hitbench.Views.Popups;

public partial class OHsMidiImportPopup : BasePopup
{
    private readonly OHsMidiImportPopupVM viewModel;
    private readonly Action<bool> complete;
    private FrameworkElement? activeBody;
    private int transitionVersion;
    private int? colorTrackIndex;
    private bool completed;

    protected override bool ShouldBubbleApplicationClose => false;

    public OHsMidiImportPopup(OHsMidiImportPopupVM vm, Action<bool>? complete = null)
    {
        viewModel = vm;
        this.complete = complete ?? (accepted => DialogResult = accepted);
        InitializeComponent();
        DataContext = vm;
        ApplyStep(false);
        vm.PropertyChanged += OnDraftChanged;
        Loaded += (_, _) =>
        {
            RefreshWorkArea();
            SystemParameters.StaticPropertyChanged += OnSystemSettingsChanged;
            ApplyStep(false);
            FocusStep();
        };
        DpiChanged += (_, _) => RefreshWorkArea();
        LocationChanged += (_, _) => RefreshWorkArea();
        Closed += (_, _) =>
        {
            SystemParameters.StaticPropertyChanged -= OnSystemSettingsChanged;
            vm.PropertyChanged -= OnDraftChanged;
            SettleBodies();
        };
    }

    private void RefreshWorkArea()
    {
        var area = WindowWorkArea.GetClientSize(this);
        if (area.IsEmpty || area.Width <= 0 || area.Height <= 0) return;
        MaxWidth = area.Width;
        MaxHeight = area.Height;
    }

    private void OnSystemSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SystemParameters.ClientAreaAnimation) or nameof(SystemParameters.HighContrast))
        {
            if (Dispatcher.CheckAccess()) SettleBodies();
            else Dispatcher.BeginInvoke(SettleBodies);
        }
    }

    private void OnDraftChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(viewModel.CurrentStep))
        {
            ApplyStep(SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast);
            FocusStep();
        }
        else if (e.PropertyName == nameof(viewModel.IsColorPanelOpen))
        {
            TrackList.IsEnabled = !viewModel.IsColorPanelOpen;
            if (viewModel.IsColorPanelOpen) ColorInput.Focus();
            else if (colorTrackIndex is int trackIndex)
            {
                var row = viewModel.Tracks.First(track => track.TrackIndex == trackIndex);
                var action = GetRowControls(row).OfType<Button>().FirstOrDefault();
                if (action?.Focus() != true) FocusStep();
                colorTrackIndex = null;
            }
        }
    }

    internal void ApplyStep(bool animate)
    {
        var outgoing = activeBody;
        SettleBodies();
        var step = viewModel.CurrentStep;
        activeBody = step switch
        {
            OHsMidiImportStep.Tracks => TrackList,
            OHsMidiImportStep.Conflicts => ConflictsBody,
            _ => ImportBody
        };
        UpdateProgress(TracksProgress, OHsMidiImportStep.Tracks);
        UpdateProgress(ConflictsProgress, OHsMidiImportStep.Conflicts);
        UpdateProgress(ImportProgress, OHsMidiImportStep.Import);
        BackAction.Visibility = viewModel.IsTracksStep ? Visibility.Collapsed : Visibility.Visible;
        var rightToLeft = FlowDirection == FlowDirection.RightToLeft;
        BackAction.ButtonIcon = FindResource(rightToLeft ? "AngleRight" : "AngleLeft");
        ForwardAction.ButtonIcon = FindResource(viewModel.IsImportStep ? "Download" : rightToLeft ? "AngleLeft" : "AngleRight");
        ForwardAction.ButtonText = viewModel.IsImportStep ? "Import" : "Next";
        AutomationProperties.SetName(ForwardAction, ForwardAction.ButtonText);
        SettleBodies();
        if (!animate || outgoing is null || outgoing == activeBody) return;

        var version = transitionVersion;
        outgoing.Visibility = Visibility.Visible;
        outgoing.BeginAnimation(OpacityProperty, CreateFade(1, 0, EasingMode.EaseIn));
        var entrance = CreateFade(0, 1, EasingMode.EaseOut);
        entrance.Completed += (_, _) => { if (version == transitionVersion) SettleBodies(); };
        activeBody.BeginAnimation(OpacityProperty, entrance);
    }

    private void UpdateProgress(TextBlock label, OHsMidiImportStep step)
    {
        label.Tag = step == viewModel.CurrentStep ? "Active" : step < viewModel.CurrentStep ? "Complete" : null;
        AutomationProperties.SetName(label, label.Text + (step == viewModel.CurrentStep ? ", current step" :
            step < viewModel.CurrentStep ? ", completed" : string.Empty));
    }

    private void SettleBodies()
    {
        transitionVersion++;
        foreach (var body in new FrameworkElement[] { TrackList, ConflictsBody, ImportBody })
        {
            var active = body == activeBody;
            body.BeginAnimation(OpacityProperty, null);
            body.Opacity = 1;
            body.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            body.IsHitTestVisible = active;
            body.IsEnabled = active && (body != TrackList || !viewModel.IsColorPanelOpen);
            AutomationProperties.SetIsOffscreenBehavior(body, active ? IsOffscreenBehavior.Default : IsOffscreenBehavior.Offscreen);
        }
    }

    private static DoubleAnimation CreateFade(double from, double to, EasingMode easing) =>
        new(from, to, TimeSpan.FromMilliseconds(160)) { EasingFunction = new CubicEase { EasingMode = easing } };

    protected override void OnCloseButtonClick() => TryComplete(false);

    internal void TryComplete(bool accepted)
    {
        if (completed || accepted && viewModel.GetSelection() is null) return;
        completed = true;
        complete(accepted);
    }

    private void Advance()
    {
        if (viewModel.IsImportStep) TryComplete(true);
        else if (viewModel.NextCommand.CanExecute(null)) viewModel.NextCommand.Execute(null);
    }

    private void OnForward(object sender, RoutedEventArgs e) => Advance();

    private void OnOpenColor(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: OHsMidiTrackDraft track } button) return;
        if (OHsTrackPalette.ResolveBrush(button, track.TrackIndex, null) is not SolidColorBrush brush) return;
        var color = brush.Color;
        if (viewModel.OpenColorPanel(track.TrackIndex, $"#{color.R:X2}{color.G:X2}{color.B:X2}"))
            colorTrackIndex = track.TrackIndex;
    }

    internal bool HandleKey(Key key, DependencyObject? origin = null, ModifierKeys modifiers = ModifierKeys.None)
    {
        if (key == Key.F6 && modifiers is ModifierKeys.None or ModifierKeys.Shift)
        {
            GetFocusTarget(origin, modifiers == ModifierKeys.Shift)?.Focus();
            return true;
        }
        if (modifiers != ModifierKeys.None) return false;
        if (key == Key.Escape)
        {
            if (viewModel.IsColorPanelOpen) viewModel.CancelColorCommand.Execute(null);
            else if (!viewModel.IsDirty) TryComplete(false);
            return true;
        }
        if (key == Key.Enter)
        {
            var action = DependencyObjectTree.FindAncestor<ButtonBase>(origin);
            if (action is { IsEnabled: false }) return true;
            if (action is not null)
            {
                if (action == ForwardAction) Advance();
                else if (action == BackAction) viewModel.BackCommand.Execute(null);
                else if (action is BalloonButton balloon) balloon.InvokeAction();
                else if (action is Button button) button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
                else return false;
            }
            else if (viewModel.IsColorPanelOpen || DependencyObjectTree.FindAncestor<TextBox>(origin) is not null) return false;
            else Advance();
            return true;
        }
        if (viewModel.IsConflictsStep && (origin is null || DependencyObjectTree.IsDescendantOf(origin, TimingModes)) &&
            key is Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End)
        {
            var forward = key == Key.Down || key == Key.Right && FlowDirection == FlowDirection.LeftToRight ||
                key == Key.Left && FlowDirection == FlowDirection.RightToLeft;
            viewModel.SelectedMode = key == Key.Home ? OHsMidiImportMode.AsIs : key == Key.End ? OHsMidiImportMode.ProjectBpm :
                (OHsMidiImportMode)(((int)viewModel.SelectedMode + (forward ? 1 : 2)) % 3);
            TimingChoiceControl()?.Focus();
            return true;
        }
        return false;
    }

    private SegmentedToggleOption? TimingChoiceControl() =>
        TimingModes.Items.OfType<SegmentedToggleOption>().FirstOrDefault(option => Equals(option.Value, viewModel.SelectedMode));

    private void FocusStep()
    {
        var target = viewModel.IsTracksStep ? FindRowEdge(0, false)
            : viewModel.IsConflictsStep ? TimingChoiceControl() : ForwardAction;
        (target ?? GetFocusTarget(null, false))?.Focus();
    }

    internal FrameworkElement? GetFocusTarget(DependencyObject? source, bool reverse)
    {
        if (viewModel.IsColorPanelOpen)
            return CycleFocus([ColorInput, HueInput, CancelColorAction, SaveColorAction], source, reverse);

        var close = GetTemplateChild("PART_CloseButton") as BalloonButton;
        var actions = new FrameworkElement?[] { BackAction, ForwardAction, close };
        if (viewModel.IsConflictsStep)
            return CycleFocus([.. TimingModes.Items.OfType<SegmentedToggleOption>(), .. actions], source, reverse);
        if (!viewModel.IsTracksStep) return CycleFocus(actions, source, reverse);

        if (DependencyObjectTree.FindAncestor<ListBoxItem>(source)?.DataContext is OHsMidiTrackDraft row)
        {
            var controls = GetRowControls(row);
            var index = Array.FindIndex(controls, control => DependencyObjectTree.IsDescendantOf(source, control));
            if (index < 0 && controls.Length > 0) return reverse ? controls[^1] : controls[0];
            var next = index + (reverse ? -1 : 1);
            if (next >= 0 && next < controls.Length) return controls[next];
            var rowIndex = TrackList.Items.IndexOf(row) + (reverse ? -1 : 1);
            return FindRowEdge(rowIndex, reverse) ?? CycleFocus(actions, null, reverse);
        }

        var available = actions.OfType<FrameworkElement>().Where(IsAvailable).ToArray();
        var current = Array.FindIndex(available, control => DependencyObjectTree.IsDescendantOf(source, control));
        if (current >= 0)
        {
            var next = current + (reverse ? -1 : 1);
            if (next >= 0 && next < available.Length) return available[next];
        }
        return FindRowEdge(reverse ? TrackList.Items.Count - 1 : 0, reverse) ?? CycleFocus(actions, source, reverse);
    }

    private FrameworkElement? FindRowEdge(int index, bool reverse)
    {
        for (; index >= 0 && index < viewModel.Tracks.Count; index += reverse ? -1 : 1)
        {
            var row = viewModel.Tracks[index];
            if (!row.CanSelect) continue;
            var controls = GetRowControls(row);
            if (controls.Length > 0) return reverse ? controls[^1] : controls[0];
        }
        return null;
    }

    private Control[] GetRowControls(OHsMidiTrackDraft row)
    {
        if (TrackList.ItemContainerGenerator.ContainerFromItem(row) is not ListBoxItem)
        {
            TrackList.ScrollIntoView(row);
            TrackList.UpdateLayout();
        }
        return TrackList.ItemContainerGenerator.ContainerFromItem(row) is ListBoxItem container
            ? Descendants(container).OfType<Control>().Where(control =>
                control is CheckBox or TextBox or Button && IsAvailable(control)).ToArray()
            : [];
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (var child in DependencyObjectTree.GetChildren(root))
        {
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static bool IsAvailable(FrameworkElement element) =>
        element.Focusable && element.IsEnabled && element.IsVisible;

    private static FrameworkElement? CycleFocus(IEnumerable<FrameworkElement?> candidates, DependencyObject? source, bool reverse)
    {
        var available = candidates.OfType<FrameworkElement>().Where(IsAvailable).ToArray();
        if (available.Length == 0) return null;
        var index = Array.FindIndex(available, control => DependencyObjectTree.IsDescendantOf(source, control));
        if (index < 0) return reverse ? available[^1] : available[0];
        return available[(index + (reverse ? available.Length - 1 : 1)) % available.Length];
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (HandleKey(e.Key == Key.System ? e.SystemKey : e.Key, e.OriginalSource as DependencyObject, Keyboard.Modifiers))
        {
            e.Handled = true;
            return;
        }
        base.OnPreviewKeyDown(e);
    }
}
