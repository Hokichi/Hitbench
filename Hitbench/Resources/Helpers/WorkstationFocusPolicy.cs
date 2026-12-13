using System.Windows;
using System.Windows.Input;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Hitbench.Resources.CustomControls;

namespace Hitbench.Resources.Helpers;

internal sealed class WorkstationFocusPolicy : IDisposable
{
    private static readonly DependencyProperty PolicyProperty = DependencyProperty.RegisterAttached(
        "Policy", typeof(WorkstationFocusPolicy), typeof(WorkstationFocusPolicy));

    private readonly FrameworkElement root;
    private readonly object priorScope;
    private FrameworkElement? target;
    private object? targetDataContext;
    private AdornerLayer? indicatorLayer;
    private WorkstationInteractionAdorner? indicator;

    internal WorkstationFocusPolicy(FrameworkElement root)
    {
        this.root = root;
        priorScope = root.ReadLocalValue(FocusManager.IsFocusScopeProperty);
        root.SetValue(PolicyProperty, this);
        FocusManager.SetIsFocusScope(root, true);
        root.AddHandler(Keyboard.PreviewGotKeyboardFocusEvent,
            new KeyboardFocusChangedEventHandler(OnPreviewFocus), true);
        root.AddHandler(FocusManager.GotFocusEvent, new RoutedEventHandler(OnLogicalFocus), true);
        root.PreviewKeyDown += ForwardKey;
        root.PreviewKeyUp += ForwardKey;
        root.IsKeyboardFocusedChanged += OnRootFocusChanged;
        root.AddHandler(UIElement.PreviewMouseDownEvent, new MouseButtonEventHandler(OnPointerDown), true);
    }

    internal FrameworkElement? InteractionTarget =>
        target is { IsVisible: true, IsEnabled: true } &&
        ReferenceEquals(FindOwner(target), root) && ReferenceEquals(targetDataContext, target.DataContext)
            ? target : null;

    internal static FrameworkElement? FindOwner(DependencyObject? target) => FindPolicy(target)?.root;

    internal static WorkstationFocusPolicy? FindPolicy(DependencyObject? target)
    {
        for (var item = target; item is not null; item = Parent(item))
            if (item.GetValue(PolicyProperty) is WorkstationFocusPolicy policy)
                return policy;
        return null;
    }

    private static DependencyObject? Parent(DependencyObject item) => item switch
    {
        Visual or Visual3D => VisualTreeHelper.GetParent(item),
        FrameworkContentElement content => content.Parent ?? ContentOperations.GetParent(content),
        ContentElement content => ContentOperations.GetParent(content),
        _ => null
    };

    internal void SetTarget(FrameworkElement? element)
    {
        if (target is not null)
        {
            target.DataContextChanged -= OnTargetChanged;
            target.IsVisibleChanged -= OnTargetChanged;
            target.IsEnabledChanged -= OnTargetChanged;
            target.Unloaded -= OnTargetUnloaded;
        }
        target = element;
        targetDataContext = element?.DataContext;
        if (target is not null)
        {
            target.DataContextChanged += OnTargetChanged;
            target.IsVisibleChanged += OnTargetChanged;
            target.IsEnabledChanged += OnTargetChanged;
            target.Unloaded += OnTargetUnloaded;
        }
        RefreshIndicator();
    }

    private void OnTargetUnloaded(object sender, RoutedEventArgs e) => SetTarget(null);
    private void OnTargetChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (InteractionTarget is null) SetTarget(null);
    }

    private void OnRootFocusChanged(object sender, DependencyPropertyChangedEventArgs e) => RefreshIndicator();

    private void RefreshIndicator()
    {
        if (indicator is not null) indicatorLayer?.Remove(indicator);
        indicator = null;
        indicatorLayer = null;
        if (!root.IsKeyboardFocused || InteractionTarget is not { } current ||
            current.TryFindResource("OHsSampleManagerKeyboardFocusStyle") is not Style style ||
            AdornerLayer.GetAdornerLayer(current) is not { } layer) return;
        indicatorLayer = layer;
        indicator = new WorkstationInteractionAdorner(current, style);
        layer.Add(indicator);
    }

    internal void AttachHostedContent(FrameworkElement content)
    {
        content.SetValue(PolicyProperty, this);
        content.AddHandler(Keyboard.PreviewGotKeyboardFocusEvent,
            new KeyboardFocusChangedEventHandler(OnPreviewFocus), true);
        content.AddHandler(FocusManager.GotFocusEvent, new RoutedEventHandler(OnLogicalFocus), true);
    }

    internal void DetachHostedContent(FrameworkElement content)
    {
        content.ClearValue(PolicyProperty);
        content.RemoveHandler(Keyboard.PreviewGotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnPreviewFocus));
        content.RemoveHandler(FocusManager.GotFocusEvent, new RoutedEventHandler(OnLogicalFocus));
    }

    internal static bool SelectTarget(FrameworkElement element)
    {
        var policy = FindPolicy(element);
        if (policy is null) return element.Focus();
        if (!element.IsVisible || !element.IsEnabled) return false;
        policy.SetTarget(element);
        policy.RequestFocus();
        return true;
    }

    internal void RestoreAfterPopup(Window? owner)
    {
        if (owner?.IsActive != true || !root.IsLoaded || !root.IsVisible ||
            !root.IsEnabled || !ReferenceEquals(FindPolicy(root), this)) return;
        if (Keyboard.FocusedElement is null || ReferenceEquals(Keyboard.FocusedElement, owner) ||
            ReferenceEquals(FindOwner(Keyboard.FocusedElement as DependencyObject), root))
            RequestFocus();
    }

    private void RequestFocus()
    {
        FocusManager.SetFocusedElement(root, root);
        if (!root.IsKeyboardFocused && root.IsVisible && root.IsEnabled && Window.GetWindow(root)?.IsActive == true)
            root.Focus();
    }

    private void OnPointerDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source || !ReferenceEquals(FindPolicy(source), this)) return;
        FrameworkElement? candidate = null;
        for (var item = source; item is not null && !ReferenceEquals(item, root); item = Parent(item))
        {
            if (e.ChangedButton == MouseButton.Left && item is SegmentedToggleOption) return;
            if (candidate is null && item is FrameworkElement { Focusable: true, IsEnabled: true } element)
                candidate = element;
        }
        SetTarget(candidate);
        RequestFocus();
    }

    private void ForwardKey(object sender, KeyEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, root) || InteractionTarget is not { } destination ||
            PresentationSource.FromVisual(root) is not { } source || e.Key == Key.System) return;
        if (e.IsRepeat && e.Key is Key.Enter or Key.Space or Key.Delete)
        {
            e.Handled = true;
            return;
        }
        var forwarded = new KeyEventArgs(e.KeyboardDevice, source, e.Timestamp, e.Key) { RoutedEvent = e.RoutedEvent };
        destination.RaiseEvent(forwarded);
        if (!forwarded.Handled)
        {
            forwarded.RoutedEvent = e.RoutedEvent == Keyboard.PreviewKeyDownEvent ? Keyboard.KeyDownEvent : Keyboard.KeyUpEvent;
            destination.RaiseEvent(forwarded);
        }
        e.Handled = forwarded.Handled;
    }

    private void OnPreviewFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is not DependencyObject child || !IsOwnedChild(child)) return;
        e.Handled = true;
        SetTarget(child as FrameworkElement);
        RequestFocus();
    }

    private void OnLogicalFocus(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject child || !IsOwnedChild(child)) return;
        SetTarget(child as FrameworkElement);
        for (var scope = FocusManager.GetFocusScope(child); scope is not null; scope = Parent(scope))
        {
            if (ReferenceEquals(FocusManager.GetFocusedElement(scope), child))
                FocusManager.SetFocusedElement(scope, ReferenceEquals(scope, root) ? root : null);
        }
        FocusManager.SetFocusedElement(root, root);
    }

    private bool IsOwnedChild(DependencyObject child) =>
        !ReferenceEquals(child, root) && ReferenceEquals(FindPolicy(child), this);

    public void Dispose()
    {
        SetTarget(null);
        root.RemoveHandler(Keyboard.PreviewGotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnPreviewFocus));
        root.RemoveHandler(FocusManager.GotFocusEvent, new RoutedEventHandler(OnLogicalFocus));
        root.PreviewKeyDown -= ForwardKey;
        root.PreviewKeyUp -= ForwardKey;
        root.IsKeyboardFocusedChanged -= OnRootFocusChanged;
        root.RemoveHandler(UIElement.PreviewMouseDownEvent, new MouseButtonEventHandler(OnPointerDown));
        root.ClearValue(PolicyProperty);
        if (priorScope == DependencyProperty.UnsetValue) root.ClearValue(FocusManager.IsFocusScopeProperty);
        else root.SetValue(FocusManager.IsFocusScopeProperty, priorScope);
    }
}
