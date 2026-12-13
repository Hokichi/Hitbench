using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Hitbench.Resources.CustomControls;
using Hitbench.Resources.DataModels;
using Hitbench.Resources.Helpers;
using Hitbench.ViewModels.Popups;
namespace Hitbench.Views.Popups;

public partial class OHsKeysMappingDrawer : UserControl, IOHsShellDrawer
{
    private readonly KeysMappingDrawerVM viewModel;
    public OHsKeysMappingDrawer(KeysMappingDrawerVM viewModel)
    {
        InitializeComponent(); this.viewModel = viewModel; DataContext = viewModel;
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        KeySelector.PreviewMouseWheel += OnKeyboardWheel;
        Loaded += (_, _) => { if (!centered) KeySelector.LayoutUpdated += OnInitialKeyboardLayout; };
        Unloaded += (_, _) => KeySelector.LayoutUpdated -= OnInitialKeyboardLayout;
    }
    private void OnPianoScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, sender) || sender is not ScrollViewer scroll || PianoScrollBar is null) return;
        PianoScrollBar.SetCurrentValue(System.Windows.Controls.Primitives.RangeBase.MaximumProperty, scroll.ScrollableWidth);
        PianoScrollBar.SetCurrentValue(System.Windows.Controls.Primitives.ScrollBar.ViewportSizeProperty, scroll.ViewportWidth);
        PianoScrollBar.SetCurrentValue(System.Windows.Controls.Primitives.RangeBase.ValueProperty, scroll.HorizontalOffset);
    }
    private void OnPianoScroll(object sender, System.Windows.Controls.Primitives.ScrollEventArgs e)
    {
        Descendants(KeySelector).OfType<ScrollViewer>().FirstOrDefault()?.ScrollToHorizontalOffset(e.NewValue);
        e.Handled = true;
    }
    private bool centered, reconciling;
    private int keyboardWheelRemainder;
    private async void OnPianoKeyMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!KeySelector.IsEnabled || e.OriginalSource is not DependencyObject source ||
            ItemsControl.ContainerFromElement(KeySelector, source) is not ListBoxItem { DataContext: KeyMappingEntry entry } key) return;
        e.Handled = true;
        await ActivatePianoKeyAsync(entry);
        if (Mouse.LeftButton == MouseButtonState.Pressed && key.IsEnabled && ReferenceEquals(key.DataContext, viewModel.SelectedEntry))
            key.CaptureMouse();
    }
    private void OnPianoKeyMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (Mouse.Captured is ListBoxItem key && ItemsControl.ItemsControlFromItemContainer(key) == KeySelector)
            key.ReleaseMouseCapture();
    }
    private async void OnPianoKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Space) || Keyboard.Modifiers != ModifierKeys.None || !KeySelector.IsEnabled ||
            e.OriginalSource is not DependencyObject source ||
            ItemsControl.ContainerFromElement(KeySelector, source) is not ListBoxItem { DataContext: KeyMappingEntry entry }) return;
        e.Handled = true;
        await ActivatePianoKeyAsync(entry);
    }
    private async Task ActivatePianoKeyAsync(KeyMappingEntry entry)
    {
        try { await viewModel.ActivateKeyAsync(entry.Key); }
        catch (Exception error) { viewModel.ErrorMessage = error.Message; }
        finally
        {
            reconciling = true;
            try
            {
                KeySelector.SelectedItem = viewModel.SelectedEntry;
                if (viewModel.CanEditMapping && ReferenceEquals(viewModel.SelectedEntry, entry))
                    (KeySelector.ItemContainerGenerator.ContainerFromItem(entry) as UIElement)?.Focus();
            }
            finally { reconciling = false; }
        }
    }
    internal static double GetInitialKeyboardOffset(double start, double end, double viewport, double extent) =>
        !double.IsFinite(start + end + viewport + extent) || viewport <= 0 || extent <= 0 ? 0 : Math.Clamp((start + end - viewport) / 2,0,Math.Max(0,extent-viewport));
    private async void OnKeySelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (reconciling || e.AddedItems.OfType<KeyMappingEntry>().FirstOrDefault() is not { } row) return;
        try { await viewModel.SelectKeyAsync(row.Key); }
        catch (Exception error) { viewModel.ErrorMessage = error.Message; }
        finally { reconciling = true; KeySelector.SelectedItem = viewModel.SelectedEntry; reconciling = false; }
    }
    public event EventHandler? CloseRequested;
    public bool CanDismiss => viewModel.CanClose;
    public bool TryPrepareClose() { if (!CanDismiss) return false; viewModel.PrepareClose(); return true; }
    public void FocusInitialAction()
    {
        KeySelector.UpdateLayout();
        TryCenterKeyboard();
        WorkstationFocusPolicy.SelectTarget(LoadAction);
    }
    private void OnInitialKeyboardLayout(object? sender, EventArgs e) => TryCenterKeyboard();
    private void TryCenterKeyboard()
    {
        if (centered || !viewModel.CanEditMapping) return;
        if (Descendants(KeySelector).OfType<ScrollViewer>().FirstOrDefault() is not { ViewportWidth: > 0, ExtentWidth: > 0 } scroll ||
            KeySelector.ItemContainerGenerator.ContainerFromIndex(0) is not FrameworkElement { ActualWidth: > 0 } first) return;
        centered = true;
        KeySelector.LayoutUpdated -= OnInitialKeyboardLayout;
        // Four preceding octaves contain 28 natural keys; sharps overlay their boundaries.
        scroll.ScrollToHorizontalOffset(GetInitialKeyboardOffset(28 * first.ActualWidth, 35 * first.ActualWidth, scroll.ViewportWidth, scroll.ExtentWidth));
    }
    private void OnKeyboardWheel(object sender, MouseWheelEventArgs e)
    {
        if (Descendants(KeySelector).OfType<ScrollViewer>().FirstOrDefault() is not { } scroll) return;
        keyboardWheelRemainder += e.Delta;
        var steps = keyboardWheelRemainder / Mouse.MouseWheelDeltaForOneLine;
        keyboardWheelRemainder %= Mouse.MouseWheelDeltaForOneLine;
        // Use the platform's horizontal line scrolling, preserving high-resolution wheel deltas.
        for (var step = 0; step < Math.Abs(steps); step++)
            if (steps > 0) scroll.LineLeft(); else scroll.LineRight();
        e.Handled = true;
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    { yield return root; for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) foreach (var child in Descendants(VisualTreeHelper.GetChild(root, i))) yield return child; }
    internal bool HandleNavigationKey(Key key, ModifierKeys modifiers)
    {
        var scroll = Descendants(KeySelector).OfType<ScrollViewer>().FirstOrDefault(); if (scroll is null) return false;
        if (modifiers == ModifierKeys.Alt && key is Key.End or Key.Home)
        {
            if (KeySelector.Items.Count == 0) return false;
            var index = key == Key.End ? viewModel.Rows.Count - 1 : 0;
            Descendants(KeySelector).OfType<OHsKeysMappingPianoPanel>().FirstOrDefault()?.BringIndexIntoViewPublic(index);
            KeySelector.UpdateLayout();
            if (KeySelector.ItemContainerGenerator.ContainerFromIndex(index) is DependencyObject container)
                (container as UIElement)?.Focus();
            return true;
        }
        if (modifiers == ModifierKeys.None && key == Key.PageDown) scroll.PageRight();
        else if (modifiers == ModifierKeys.None && key == Key.PageUp) scroll.PageLeft();
        else return false;
        KeySelector.UpdateLayout(); return true;
    }
    internal bool HandleNavigationKey(Key key, Key systemKey, ModifierKeys modifiers) =>
        HandleNavigationKey(key == Key.System ? systemKey : key, modifiers);
    private void OnCloseClick(object sender, RoutedEventArgs e) { if (CanDismiss) CloseRequested?.Invoke(this, EventArgs.Empty); }
    private async void OnMappingLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (WorkstationFocusPolicy.FindPolicy(this) is not null) return;
        for (var target = e.NewFocus as DependencyObject; target is not null; target = target is FrameworkContentElement content ? content.Parent : target is Visual ? VisualTreeHelper.GetParent(target) : null)
            if (ReferenceEquals(target,ClearAllMappingsAction) || ReferenceEquals(target,DeleteSelectedMappingAction) || ReferenceEquals(target,LoadSelectedSampleAction)) return;
        if (sender is TextBox { DataContext: KeyMappingEntry row } input) await CommitInputAsync(row.Key,input.Text);
    }
    private async void OnMappingKeyDown(object sender, KeyEventArgs e)
    { if (e.Key == Key.Enter && sender is TextBox { DataContext: KeyMappingEntry row } input) { e.Handled = true; await CommitInputAsync(row.Key, input.Text); } }
    private async Task CommitInputAsync(string key, string text)
    { try { await viewModel.CommitMappingAsync(key, text); } catch (OperationCanceledException) { } catch (Exception error) { viewModel.ErrorMessage = error.Message; } }

    private bool mappingEditorOpen;
    internal Func<OHsDrawerTextEditorPopup, bool?>? PresentTextEditor { get; set; }

    private void OnEditMappingClick(object sender, RoutedEventArgs e) => OpenMappingEditor();

    private void OnMappingInputPointerDown(object sender, MouseButtonEventArgs e)
    {
        if (WorkstationFocusPolicy.FindPolicy(this) is null) return;
        e.Handled = true;
        OpenMappingEditor();
    }

    private void OpenMappingEditor()
    {
        var policy = WorkstationFocusPolicy.FindPolicy(this);
        if (mappingEditorOpen || policy is null || !viewModel.CanEditSelectedMapping ||
            viewModel.SelectedEntry is not { } entry) return;
        var owner = Window.GetWindow(this);
        if (PresentTextEditor is null && (!IsLoaded || owner?.IsActive != true)) return;
        mappingEditorOpen = true;
        var priorError = entry.Error;
        try
        {
            var popup = new OHsDrawerTextEditorPopup("Selected key sample path", entry.DraftFileName ?? string.Empty,
                draft => viewModel.CommitMappingAsync(entry.Key, draft), MappingInput.Style,
                feedbackBinding: new Binding(nameof(KeyMappingEntry.Error)) { Source = entry, Mode = BindingMode.OneWay })
                { Owner = owner, FlowDirection = FlowDirection, DataContext = entry };
            var accepted = PresentTextEditor is { } present ? present(popup) : popup.ShowDialog();
            if (accepted != true) entry.Error = priorError;
        }
        catch (Exception error)
        {
            entry.Error = priorError;
            viewModel.ErrorMessage = error.Message;
        }
        finally
        {
            mappingEditorOpen = false;
            policy.RestoreAfterPopup(owner);
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var policy = WorkstationFocusPolicy.FindPolicy(this);
        if (e.Key == Key.F6 && Keyboard.Modifiers == ModifierKeys.None && policy is not null)
        {
            var targets = Descendants(this).OfType<Control>()
                .Where(control => control.IsEnabled && control.IsVisible &&
                    (control is BalloonButton || ReferenceEquals(control, MappingInput)))
                .ToArray();
            var index = Array.IndexOf(targets, policy.InteractionTarget as Control);
            if (targets.Length > 0) policy.SetTarget(targets[(index + 1) % targets.Length]);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && policy is not null &&
            ReferenceEquals(policy.InteractionTarget, MappingInput))
        {
            e.Handled = true;
            if (!e.IsRepeat) OpenMappingEditor();
            return;
        }
        if (e.Key == Key.Escape) { e.Handled = true; if (CanDismiss) CloseRequested?.Invoke(this, EventArgs.Empty); return; }
        if (HandleNavigationKey(e.Key, e.SystemKey, Keyboard.Modifiers)) { e.Handled = true; return; }
        base.OnPreviewKeyDown(e);
    }
}
