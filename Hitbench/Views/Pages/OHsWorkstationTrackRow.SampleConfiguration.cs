using Hitbench.Resources.CustomControls;
using Hitbench.Core.Entities;
using Hitbench.Services.Ui;
using System.Windows.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Hitbench.ViewModels.Shell;

namespace Hitbench.Views.Pages;

public partial class OHsWorkstationTrackRow
{
    internal Action<bool, UIElement?>? PresentSampleConfiguration { get; set; }
    internal bool IsSampleConfigurationOpen { get; private set; }
    private Guid? configurationToken;
    private WorkstationPageVM? configurationOwner;
    private Window? configurationWindow;
    private DispatcherOperation? configurationDismissal;
    private DispatcherOperation? sampleDropdownOpeningScroll;
    private bool awaitingConfigurationInput;
    private bool refreshingConfiguredAppearance;

    public static readonly DependencyProperty ConfiguredTrackNameProperty = DependencyProperty.Register(
        nameof(ConfiguredTrackName), typeof(string), typeof(OHsWorkstationTrackRow),
        new PropertyMetadata("", (source, change) => ((OHsWorkstationTrackRow)source).ApplyConfiguredAppearance((string)change.NewValue, isColor: false)));

    public static readonly DependencyProperty ConfiguredTrackColorProperty = DependencyProperty.Register(
        nameof(ConfiguredTrackColor), typeof(string), typeof(OHsWorkstationTrackRow),
        new PropertyMetadata("#FFFFFF", (source, change) => ((OHsWorkstationTrackRow)source).ApplyConfiguredAppearance((string)change.NewValue, isColor: true)));

    public string ConfiguredTrackName
    {
        get => (string)GetValue(ConfiguredTrackNameProperty);
        set => SetValue(ConfiguredTrackNameProperty, value);
    }

    public string ConfiguredTrackColor
    {
        get => (string)GetValue(ConfiguredTrackColorProperty);
        set => SetValue(ConfiguredTrackColorProperty, value);
    }

    private void ApplyConfiguredAppearance(string value, bool isColor)
    {
        if (refreshingConfiguredAppearance || !IsSampleConfigurationOpen ||
            configurationOwner is not { } owner || configurationToken is not { } token) return;

        var accepted = isColor ? owner.TrySetConfiguredTrackColor(token, value) : owner.TrySetConfiguredTrackName(token, value);
        if (!accepted) RefreshConfiguredAppearance();
    }

    private void RefreshConfiguredAppearance()
    {
        if (!IsSampleConfigurationOpen || Track is not { } track || configurationOwner is not { } owner ||
            configurationToken is not { } token) return;

        refreshingConfiguredAppearance = true;
        try
        {
            SetCurrentValue(ConfiguredTrackNameProperty, owner.GetConfiguredTrackDisplayName(track));
            if (TrackBrush is SolidColorBrush brush)
            {
                var color = brush.Color;
                SetCurrentValue(ConfiguredTrackColorProperty, new RgbColor(color.R, color.G, color.B).ToHex());
            }
            TrackConfigurationAppearancePanel.IsEnabled = owner.CanEditConfiguredTrackAppearance(token);
        }
        finally { refreshingConfiguredAppearance = false; }
    }

    private bool IsAppearanceSection => Equals(TrackConfigurationSections.SelectedValue, "Appearance");

    private void OnTrackConfigurationSectionSelected(object sender, RoutedEventArgs e)
    {
        RefreshTrackConfigurationSection();
        TrackConfigurationViewport.ScrollToTop();
    }

    private void RefreshTrackConfigurationSection()
    {
        TrackConfigurationSamplePanel.Visibility = IsAppearanceSection ? Visibility.Hidden : Visibility.Visible;
        TrackConfigurationAppearancePanel.Visibility = IsAppearanceSection ? Visibility.Visible : Visibility.Hidden;
    }

    internal static double GetTrackConfigurationViewportLimit(double workAreaHeight, double chromeHeight) =>
        Math.Max(0, workAreaHeight - chromeHeight);

    private void RefreshTrackConfigurationViewport()
    {
        if (configurationWindow is not { } window || WindowWorkArea.GetClientSize(window) is not { IsEmpty: false } workArea)
            return;

        SampleConfigurationContent.Measure(new Size(workArea.Width, double.PositiveInfinity));
        var chromeHeight = SampleConfigurationContent.DesiredSize.Height - TrackConfigurationViewport.DesiredSize.Height;
        TrackConfigurationViewport.MaxHeight = GetTrackConfigurationViewportLimit(workArea.Height, chromeHeight);
    }

    private void OnTrackConfigurationOwnerSizeChanged(object sender, SizeChangedEventArgs e) => RefreshTrackConfigurationViewport();
    private void OnTrackConfigurationLocationChanged(object? sender, EventArgs e) => RefreshTrackConfigurationViewport();
    private void OnTrackConfigurationDpiChanged(object sender, DpiChangedEventArgs e) => RefreshTrackConfigurationViewport();

    internal UIElement? GetTrackConfigurationFocusTarget(DependencyObject? origin, bool reverse)
    {
        var segment = IsAppearanceSection ? TrackConfigurationAppearanceOption : TrackConfigurationSampleOption;
        UIElement?[] active = IsAppearanceSection
            ? [segment, TrackConfigurationNameInput, TrackConfigurationColorPicker, TrackConfigurationHue, TrackMoveUpAction, TrackMoveDownAction, TrackDeleteAction]
            : [segment, TrackSampleFileSelector, GetMetadataFocusTarget(TrackAdditionSelector), GetMetadataFocusTarget(TrackSampleTypeSelector),
                TrackMoveUpAction, TrackMoveDownAction, TrackDeleteAction];
        var targets = active.OfType<UIElement>().Where(element => element.IsEnabled && element.Focusable).ToArray();
        if (targets.Length == 0) return null;
        var index = Array.FindIndex(targets, element => Hitbench.Resources.Helpers.DependencyObjectTree.IsDescendantOf(origin, element));
        if (index < 0) return reverse ? targets[^1] : targets[0];
        return targets[(index + (reverse ? -1 : 1) + targets.Length) % targets.Length];
    }

    internal bool OpenSampleConfiguration()
    {
        if (IsSampleConfigurationOpen) return true;
        if (PresentSampleConfiguration is null && PresentationSource.FromVisual(this) is not HwndSource) return false;
        InvalidateSampleConfiguration();
        if (Track is not { } track || ViewModel is not { } owner || owner.BeginSampleConfiguration(track) is not { } token) return false;
        configurationOwner = owner; configurationToken = token; IsSampleConfigurationOpen = true;
        TrackConfigurationSampleOption.IsEnabled = track is not InstrumentalTrack;
        TrackConfigurationSections.SelectedValue = track is InstrumentalTrack ? "Appearance" : "Sample";
        RefreshTrackConfigurationSection();
        RefreshSampleConfigurationSelectors();
        RefreshConfiguredAppearance();
        var invoker = FindVisualChild<OHsTrackIdentityButton>(this);
        configurationWindow = Window.GetWindow(this);
        if (configurationWindow is not null)
        {
            configurationWindow.Deactivated += OnConfigurationWindowDeactivated;
            configurationWindow.SizeChanged += OnTrackConfigurationOwnerSizeChanged;
            configurationWindow.LocationChanged += OnTrackConfigurationLocationChanged;
            configurationWindow.DpiChanged += OnTrackConfigurationDpiChanged;
            RefreshTrackConfigurationViewport();
        }
        try
        {
            if (PresentSampleConfiguration is { } present) present(true, invoker);
            else
            {
                SampleConfigurationPopup.PlacementTarget = invoker ?? (UIElement)this;
                SampleConfigurationPopup.IsOpen = true;
            }
            return true;
        }
        catch { InvalidateSampleConfiguration(); throw; }
    }

    internal void CloseSampleConfiguration(bool restoreFocus = true)
        => CloseSampleConfiguration(restoreFocus, Mouse.LeftButton == MouseButtonState.Pressed ||
            Mouse.RightButton == MouseButtonState.Pressed || Mouse.MiddleButton == MouseButtonState.Pressed);

    internal void CloseSampleConfiguration(bool restoreFocus, bool anyMouseButtonPressed)
    {
        if (IsSampleConfigurationOpen)
        {
            IsSampleConfigurationOpen = false;
            sampleDropdownOpeningScroll?.Abort();
            sampleDropdownOpeningScroll = null;
            TrackSampleFileSelector.SetCurrentValue(ComboBox.IsDropDownOpenProperty, false);
            if (PresentSampleConfiguration is { } present) present(false, this);
            else SampleConfigurationPopup.IsOpen = false;
            SampleConfigurationPopup.PlacementTarget = null;
        }
        if (restoreFocus)
        {
            CompleteSampleConfigurationDismissal();
            if (GetRemovalFocusTarget() is FrameworkElement target)
                Hitbench.Resources.Helpers.WorkstationFocusPolicy.SelectTarget(target);
        }
        else if (configurationToken is not null && PresentSampleConfiguration is null && !awaitingConfigurationInput)
        {
            awaitingConfigurationInput = true;
            InputManager.Current.PreProcessInput += OnConfigurationDismissalInput;
            ScheduleConfigurationDismissal(anyMouseButtonPressed);
        }
    }

    internal void CompleteSampleConfigurationDismissal()
    {
        if (IsSampleConfigurationOpen) return;
        configurationDismissal?.Abort(); configurationDismissal = null;
        if (awaitingConfigurationInput) InputManager.Current.PreProcessInput -= OnConfigurationDismissalInput;
        awaitingConfigurationInput = false;
        if (configurationWindow is not null)
        {
            configurationWindow.Deactivated -= OnConfigurationWindowDeactivated;
            configurationWindow.SizeChanged -= OnTrackConfigurationOwnerSizeChanged;
            configurationWindow.LocationChanged -= OnTrackConfigurationLocationChanged;
            configurationWindow.DpiChanged -= OnTrackConfigurationDpiChanged;
        }
        configurationWindow = null;
        var token = configurationToken; var owner = configurationOwner;
        configurationToken = null; configurationOwner = null;
        if (token is { } value) owner?.EndSampleConfiguration(value);
    }

    private void InvalidateSampleConfiguration()
    {
        CloseSampleConfiguration(false);
        CompleteSampleConfigurationDismissal();
    }

    private void ScheduleConfigurationDismissal(bool anyMouseButtonPressed)
    {
        configurationDismissal?.Abort(); configurationDismissal = null;
        if (anyMouseButtonPressed) return;
        var token = configurationToken;
        configurationDismissal = Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (configurationToken == token && !IsSampleConfigurationOpen) CompleteSampleConfigurationDismissal();
        });
    }

    private void OnConfigurationDismissalInput(object sender, PreProcessInputEventArgs e)
    {
        if (e.StagingItem.Input is MouseEventArgs mouse)
        {
            mouse.Handled |= HandleConfigurationDismissalInput(mouse.RoutedEvent, mouse.LeftButton, mouse.RightButton, mouse.MiddleButton);
        }
    }

    internal bool HandleConfigurationDismissalInput(RoutedEvent routedEvent, MouseButtonState leftButton,
        MouseButtonState rightButton, MouseButtonState middleButton)
    {
        if (!awaitingConfigurationInput) return false;
        var isButton = routedEvent == Mouse.PreviewMouseDownEvent || routedEvent == Mouse.MouseDownEvent ||
            routedEvent == Mouse.PreviewMouseUpEvent || routedEvent == Mouse.MouseUpEvent;
        // The dismissing release can be consumed during native popup teardown.
        // Movement with released buttons also completes that same dismissal sequence.
        if (isButton || routedEvent == Mouse.PreviewMouseMoveEvent || routedEvent == Mouse.MouseMoveEvent)
            ScheduleConfigurationDismissal(leftButton == MouseButtonState.Pressed ||
                rightButton == MouseButtonState.Pressed || middleButton == MouseButtonState.Pressed);
        return isButton;
    }

    internal bool HandleSampleConfigurationEscape(bool? dropdownIsOpen = null)
    {
        if (!IsSampleConfigurationOpen) return false;
        // A nested native ComboBox handles its own first Escape before the containing popup closes.
        if (dropdownIsOpen ?? TrackSampleFileSelector.IsDropDownOpen) return false;
        CloseSampleConfiguration(); return true;
    }

    private void RefreshSampleConfigurationSelectors()
    {
        if (ViewModel is null || Track is null) return;
        OnSampleSelectorLoaded(TrackSampleFileSelector, new RoutedEventArgs());
        OnTrackMetadataSelectorLoaded(TrackAdditionSelector, new RoutedEventArgs());
        OnTrackMetadataSelectorLoaded(TrackSampleTypeSelector, new RoutedEventArgs());
    }
    private void OnSampleConfigurationOpened(object? sender, EventArgs e)
    {
        RefreshTrackConfigurationViewport();
        GetTrackConfigurationFocusTarget(null, reverse: false)?.Focus();
    }
    private void OnSampleConfigurationClosed(object? sender, EventArgs e) => CloseSampleConfiguration(false);
    private void OnConfigurationWindowDeactivated(object? sender, EventArgs e) => InvalidateSampleConfiguration();
    private void OnSampleConfigurationKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape && HandleSampleConfigurationEscape())
            e.Handled = true;
        else if (key == Key.F6 && Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift &&
                 !TrackSampleFileSelector.IsDropDownOpen)
        {
            GetTrackConfigurationFocusTarget(e.OriginalSource as DependencyObject, Keyboard.Modifiers == ModifierKeys.Shift)?.Focus();
            e.Handled = true;
        }
        else if (GetSampleConfigurationShortcutTarget(key, Keyboard.Modifiers) is { } target)
        {
            target.Focus();
            e.Handled = true;
        }
    }
    internal UIElement? GetSampleConfigurationShortcutTarget(Key key, ModifierKeys modifiers)
    {
        if (!IsSampleConfigurationOpen || IsAppearanceSection || TrackSampleFileSelector.IsDropDownOpen || modifiers != ModifierKeys.Alt)
            return null;

        return key switch
        {
            Key.F when TrackSampleFileSelector.IsEnabled => TrackSampleFileSelector,
            Key.A => GetMetadataFocusTarget(TrackAdditionSelector),
            Key.T => GetMetadataFocusTarget(TrackSampleTypeSelector),
            _ => null
        };
    }

    private void OnSampleDropdownOpened(object? sender, EventArgs e)
    {
        var token = configurationToken;
        sampleDropdownOpeningScroll?.Abort();
        sampleDropdownOpeningScroll = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            sampleDropdownOpeningScroll = null;
            var selector = TrackSampleFileSelector;
            if (!IsSampleConfigurationOpen || configurationToken != token || !selector.IsDropDownOpen ||
                selector.Template?.FindName("PART_Popup", selector) is not Popup { Child: { } child } ||
                FindVisualChild<ScrollViewer>(child) is not { } scrollViewer)
                return;

            scrollViewer.UpdateLayout();
            ApplySampleDropdownOpeningScroll(selector, scrollViewer);
        });
    }

    internal static void ApplySampleDropdownOpeningScroll(ComboBox selector, ScrollViewer scrollViewer)
    {
        var offset = Math.Clamp(selector.SelectedIndex, 0, scrollViewer.ScrollableHeight);
        if (scrollViewer.VerticalOffset != offset)
            scrollViewer.ScrollToVerticalOffset(offset);
    }

    private static SegmentedToggleOption? GetMetadataFocusTarget(SegmentedToggleGroup group)
    {
        if (!group.IsEnabled) return null;

        var options = group.Items.OfType<SegmentedToggleOption>().Where(option => option.IsEnabled && option.Focusable);
        return options.FirstOrDefault(option => option.IsSelected) ?? options.FirstOrDefault();
    }
}
