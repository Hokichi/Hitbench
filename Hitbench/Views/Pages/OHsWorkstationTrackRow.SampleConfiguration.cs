using Hitbench.Resources.CustomControls;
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
    private DispatcherOperation? configurationOpening;
    private DispatcherOperation? sampleDropdownOpeningScroll;
    private bool awaitingConfigurationInput;

    internal bool OpenSampleConfiguration()
    {
        if (IsSampleConfigurationOpen) return true;
        if (PresentSampleConfiguration is null && PresentationSource.FromVisual(this) is not HwndSource) return false;
        InvalidateSampleConfiguration();
        if (Track is not { } track || ViewModel is not { } owner || owner.BeginSampleConfiguration(track) is not { } token) return false;
        configurationOwner = owner; configurationToken = token; IsSampleConfigurationOpen = true;
        RefreshSampleConfigurationSelectors();
        var invoker = FindVisualChild<Resources.CustomControls.BalloonButton>(this, "ConfigSampleAction");
        configurationWindow = Window.GetWindow(this);
        if (configurationWindow is not null) configurationWindow.Deactivated += OnConfigurationWindowDeactivated;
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
            (FindVisualChild<Resources.CustomControls.BalloonButton>(this, "ConfigSampleAction") as UIElement ?? GetRemovalFocusTarget() as UIElement)?.Focus();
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
        if (configurationWindow is not null) configurationWindow.Deactivated -= OnConfigurationWindowDeactivated;
        configurationWindow = null;
        var token = configurationToken; var owner = configurationOwner;
        configurationToken = null; configurationOwner = null;
        if (token is { } value) owner?.EndSampleConfiguration(value);
    }

    private void InvalidateSampleConfiguration()
    {
        configurationOpening?.Abort(); configurationOpening = null;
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
    private void OnConfigSampleClick(object sender, RoutedEventArgs e)
    {
        var track = Track; var owner = ViewModel;
        configurationOpening?.Abort();
        // The menu releases native capture at Input priority before this anchored popup takes it.
        configurationOpening = Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            configurationOpening = null;
            if (ReferenceEquals(Track, track) && ReferenceEquals(ViewModel, owner)) OpenSampleConfiguration();
        });
        e.Handled = true;
    }
    private void OnSampleConfigurationOpened(object? sender, EventArgs e)
    {
        (GetSampleConfigurationShortcutTarget(Key.F, ModifierKeys.Alt) ??
            GetSampleConfigurationShortcutTarget(Key.A, ModifierKeys.Alt) ??
            GetSampleConfigurationShortcutTarget(Key.T, ModifierKeys.Alt))?.Focus();
    }
    private void OnSampleConfigurationClosed(object? sender, EventArgs e) => CloseSampleConfiguration(false);
    private void OnConfigurationWindowDeactivated(object? sender, EventArgs e) => InvalidateSampleConfiguration();
    private void OnSampleConfigurationKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape && HandleSampleConfigurationEscape())
            e.Handled = true;
        else if (GetSampleConfigurationShortcutTarget(key, Keyboard.Modifiers) is { } target)
        {
            target.Focus();
            e.Handled = true;
        }
    }
    internal UIElement? GetSampleConfigurationShortcutTarget(Key key, ModifierKeys modifiers)
    {
        if (!IsSampleConfigurationOpen || TrackSampleFileSelector.IsDropDownOpen || modifiers != ModifierKeys.Alt)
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
