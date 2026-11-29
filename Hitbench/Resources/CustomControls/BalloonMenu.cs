using Hitbench.Resources.Helpers;
using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace Hitbench.Resources.CustomControls;

[ContentProperty(nameof(Options))]
[TemplatePart(Name = "PART_MenuPopup", Type = typeof(Popup))]
[TemplatePart(Name = "PART_MenuSurface", Type = typeof(Border))]
[TemplatePart(Name = "PART_MenuItems", Type = typeof(ItemsControl))]
public class BalloonMenu : BalloonButton
{
    private static readonly DependencyPropertyKey IsExpandedPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsExpanded), typeof(bool), typeof(BalloonMenu), new PropertyMetadata(false));

    public static readonly DependencyProperty IsExpandedProperty = IsExpandedPropertyKey.DependencyProperty;
    private Popup? popup;
    private Border? surface;
    private bool popupRequested;
    private ItemsControl? items;
    private Window? ownerWindow;
    private BalloonMenuOption[] adoptedOptions = [];
    private bool attached;
    private bool keyboardOwned;

    static BalloonMenu()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(BalloonMenu), new FrameworkPropertyMetadata(typeof(BalloonMenu)));
        ShouldShowTextProperty.OverrideMetadata(typeof(BalloonMenu), new FrameworkPropertyMetadata(false, null, (_, _) => false));
    }

    public ObservableCollection<BalloonMenuOption> Options { get; } = [];

    public static readonly DependencyProperty OptionsSourceProperty = DependencyProperty.Register(
        nameof(OptionsSource), typeof(IEnumerable), typeof(BalloonMenu),
        new PropertyMetadata(null, (owner, args) => ((BalloonMenu)owner).RefreshOptions(args.OldValue as INotifyCollectionChanged)));

    public static readonly DependencyProperty OptionTemplateProperty = DependencyProperty.Register(
        nameof(OptionTemplate), typeof(DataTemplate), typeof(BalloonMenu),
        new PropertyMetadata(null, (owner, _) => ((BalloonMenu)owner).RefreshOptions()));

    public IEnumerable? OptionsSource
    {
        get => (IEnumerable?)GetValue(OptionsSourceProperty);
        set => SetValue(OptionsSourceProperty, value);
    }

    public DataTemplate? OptionTemplate
    {
        get => (DataTemplate?)GetValue(OptionTemplateProperty);
        set => SetValue(OptionTemplateProperty, value);
    }

    internal IReadOnlyList<BalloonMenuOption> PresentedOptions =>
        OptionsSource is null ? adoptedOptions : FindDescendants<BalloonMenuOption>(items).ToArray();

    public bool IsExpanded => (bool)GetValue(IsExpandedProperty);

    public event EventHandler? Expanded;

    public event EventHandler? Collapsed;

    internal FrameworkElement? PresentationRoot => popup?.Child as FrameworkElement;
    internal Action<bool>? PresentPopup { get; set; }
    internal long PresentationGeneration { get; private set; }
    internal BalloonMenuOption? ActiveOption { get; private set; }
    protected virtual bool OwnsKeyboardFocus => IsKeyboardFocusWithin || PresentationRoot?.IsKeyboardFocusWithin == true;

    protected virtual bool FocusMenuElement(UIElement target) => target.Focus();

    protected override AutomationPeer OnCreateAutomationPeer() => new BalloonMenuAutomationPeer(this);

    public BalloonMenu()
    {
        Options.CollectionChanged += (_, _) =>
        {
            if (OptionsSource is null) RefreshOptions();
        };
        Loaded += (_, _) =>
        {
            if (attached) return;
            attached = true;
            ObserveSource();
            AdoptOptions();
        };
        Unloaded += (_, _) =>
        {
            attached = false;
            if (OptionsSource is INotifyCollectionChanged source)
                CollectionChangedEventManager.RemoveHandler(source, OnSourceCollectionChanged);
            CloseMenu();
            ReleaseOptions();
        };
        IsEnabledChanged += (_, _) => { if (!IsEnabled) CloseMenu(); };
        DataContextChanged += (_, _) => CloseMenu();
    }

    public override void OnApplyTemplate()
    {
        DetachTemplate();
        base.OnApplyTemplate();
        popup = GetTemplateChild("PART_MenuPopup") as Popup;
        surface = GetTemplateChild("PART_MenuSurface") as Border;
        items = GetTemplateChild("PART_MenuItems") as ItemsControl;
        if (popup is not null)
        {
            popup.Closed += OnPopupClosed;
            popup.CustomPopupPlacementCallback = PlacePopup;
        }
        if (PresentationRoot is { } root)
        {
            foreach (var property in new[] { DataContextProperty, IsEnabledProperty, FlowDirectionProperty, LanguageProperty })
                BindingOperations.SetBinding(root, property, new Binding(property.Name) { Source = this, Mode = BindingMode.OneWay });
            KeyboardNavigationPolicy.BindSuppressionScope(root, this);
            root.LostKeyboardFocus += OnPopupLostFocus;
        }
        AdoptOptions();
    }

    protected override Size MeasureOverride(Size constraint)
    {
        base.MeasureOverride(constraint);
        return new Size(ButtonSize, ButtonSize);
    }

    private CustomPopupPlacement[] PlacePopup(Size popupSize, Size targetSize, Point offset)
    {
        // Align the surface inside the popup's symmetric outset, including in RTL.
        var left = FlowDirection == FlowDirection.RightToLeft
            ? -popupSize.Width
            : targetSize.Width - popupSize.Width - 2 * offset.X;
        return
        [
            new(new Point(left, targetSize.Height), PopupPrimaryAxis.Horizontal),
            new(new Point(left, -popupSize.Height - 2 * offset.Y), PopupPrimaryAxis.Horizontal)
        ];
    }

    private void RequestPopupState(bool open)
    {
        if (popupRequested == open) return;
        popupRequested = open;
        if (PresentPopup is { } present) present(open);
        else if (popup is not null) popup.SetCurrentValue(Popup.IsOpenProperty, open);
    }

    private void AdoptOptions()
    {
        if (items is null || !attached) return;
        if (OptionsSource is { } source)
        {
            items.SetValue(BalloonMenuOption.MenuOwnerProperty, this);
            items.ItemTemplate = OptionTemplate;
            items.ItemsSource = source;
            return;
        }
        if (Options.Distinct().Count() != Options.Count || Options.Any(option => option.MenuOwner is { } owner && owner != this))
            throw new InvalidOperationException("A balloon menu option may belong to only one active menu.");
        foreach (var option in Options)
        {
            option.MenuOwner = this;
            option.SetCurrentValue(ButtonSizeProperty, ActualHeight > 0 ? ActualHeight : ButtonSize);
        }
        adoptedOptions = [.. Options];
        items.ItemsSource = Options;
        // Materialize the finite controls even while closed, so their commands,
        // owner context and accessibility are ready before first activation.
        items.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
    }

    private void ReleaseOptions()
    {
        if (items is not null)
        {
            items.ClearValue(BalloonMenuOption.MenuOwnerProperty);
            items.ItemsSource = null;
            items.ItemTemplate = null;
        }
        foreach (var option in adoptedOptions)
            if (ReferenceEquals(option.MenuOwner, this)) option.MenuOwner = null;
        adoptedOptions = [];
    }

    private void RefreshOptions(INotifyCollectionChanged? previous = null)
    {
        if (previous is not null) CollectionChangedEventManager.RemoveHandler(previous, OnSourceCollectionChanged);
        CloseMenu();
        ReleaseOptions();
        ObserveSource();
        AdoptOptions();
    }

    private void ObserveSource()
    {
        if (!attached || OptionsSource is not INotifyCollectionChanged source) return;
        CollectionChangedEventManager.RemoveHandler(source, OnSourceCollectionChanged);
        CollectionChangedEventManager.AddHandler(source, OnSourceCollectionChanged);
    }

    private void OnSourceCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => CloseMenu();

    private static IEnumerable<T> FindDescendants<T>(DependencyObject? parent) where T : DependencyObject
    {
        if (parent is null) yield break;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match) yield return match;
            else foreach (var descendant in FindDescendants<T>(child)) yield return descendant;
        }
    }

    internal bool OpenMenu(bool keyboardOwned)
    {
        if (!attached || !IsEnabled || items is null || (OptionsSource is null ? Options.Count : items.Items.Count) == 0 || popup is null || surface is null) return false;
        if (IsExpanded)
        {
            if (keyboardOwned)
            {
                this.keyboardOwned = true;
                FocusFirstOption();
            }
            return true;
        }

        this.keyboardOwned = keyboardOwned;
        AdoptOptions();
        PresentationGeneration++;
        try
        {
            SetExpanded(true);
            if (!IsExpanded || !attached || !IsEnabled) return false;
            AttachPresentationEvents();
            RequestPopupState(true);
            if (keyboardOwned) FocusFirstOption();
            return IsExpanded;
        }
        catch
        {
            CloseMenu();
            throw;
        }
    }

    internal bool IsOptionAvailable(BalloonMenuOption option) =>
        attached && IsEnabled && IsExpanded && option.Visibility == Visibility.Visible && ReferenceEquals(option.MenuOwner, this) && (OptionsSource is not null || Options.Contains(option));

    protected virtual bool IsPointerWithinMenu() => IsMouseOver || PresentationRoot?.IsMouseOver == true;

    private void OnPopupLostFocus(object sender, KeyboardFocusChangedEventArgs e) => QueueFocusCheck();

    private void OnPopupClosed(object? sender, EventArgs e) => NotifyPopupClosed();

    internal void NotifyPopupClosed()
    {
        if (IsExpanded) CloseMenu();
    }

    private void OnOwnerGeometryChanged(object? sender, EventArgs e) => CloseMenu();

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (IsExpanded) CloseMenu();
    }

    public void CloseMenu(bool restoreFocus = false)
    {
        PresentationGeneration++;
        keyboardOwned = false;
        DetachPresentationEvents();
        var wasOpen = IsExpanded;
        var generation = PresentationGeneration;
        ActiveOption = null;
        SetExpanded(false);
        if (generation != PresentationGeneration) return;
        RequestPopupState(false);
        if (wasOpen && restoreFocus && attached && IsEnabled) FocusMenuElement(this);
    }

    internal void ToggleMenu()
    {
        if (IsExpanded) CloseMenu(true);
        else OpenMenu(true);
    }

    protected override void OnClick() => ToggleMenu();

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Space or Key.Down)
        {
            if (!e.IsRepeat)
            {
                if (e.Key == Key.Down) OpenMenu(true);
                else ToggleMenu();
            }
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && IsExpanded) { CloseMenu(true); e.Handled = true; }
        else base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.Key == Key.Space) e.Handled = true;
        else base.OnKeyUp(e);
    }

    internal bool HandleOptionKey(BalloonMenuOption option, Key key)
    {
        if (!IsExpanded || !ReferenceEquals(option.MenuOwner, this)) return false;
        if (key == Key.Escape) { CloseMenu(true); return true; }
        if (key is not (Key.Up or Key.Down or Key.Home or Key.End)) return false;
        keyboardOwned = true;
        if (OptionsSource is not null)
        {
            var container = ItemsControl.ContainerFromElement(items!, option);
            var position = container is null ? -1 : items!.ItemContainerGenerator.IndexFromContainer(container);
            var upward = key is Key.Up or Key.End;
            var from = key switch
            {
                Key.Home => 0,
                Key.End => items!.Items.Count - 1,
                _ => position + (upward ? -1 : 1)
            };
            FocusGeneratedOption(from, upward ? -1 : 1);
            return true;
        }
        var eligible = Options.Where(candidate => candidate.IsEnabled && candidate.Visibility == Visibility.Visible).ToArray();
        if (eligible.Length == 0) { FocusOption(null); return true; }
        var index = Array.IndexOf(eligible, option);
        var forward = key == Key.Down;
        var next = key == Key.Home ? 0 : key == Key.End ? eligible.Length - 1 :
            (Math.Max(0, index) + (forward ? 1 : -1) + eligible.Length) % eligible.Length;
        FocusOption(eligible[next]);
        return true;
    }

    private void FocusFirstOption()
    {
        if (OptionsSource is null) FocusOption(Options.FirstOrDefault(option => option.IsEnabled && option.Visibility == Visibility.Visible));
        else if (FindDescendants<VirtualizingPanel>(items).Any()) FocusGeneratedOption(0, 1);
        else
        {
            var generation = PresentationGeneration;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                if (IsExpanded && generation == PresentationGeneration && keyboardOwned) FocusGeneratedOption(0, 1);
            });
        }
    }

    private void FocusGeneratedOption(int from, int step)
    {
        var host = items!;
        var count = host.Items.Count;
        var panel = FindDescendants<VirtualizingPanel>(host).FirstOrDefault();
        for (var offset = 0; offset < count; offset++)
        {
            var index = (from + step * offset + count) % count;
            var container = host.ItemContainerGenerator.ContainerFromIndex(index);
            if (container is null && panel is not null)
            {
                panel.BringIndexIntoViewPublic(index);
                host.UpdateLayout();
                container = host.ItemContainerGenerator.ContainerFromIndex(index);
            }

            if (container is FrameworkElement element) element.ApplyTemplate();
            if (FindDescendants<BalloonMenuOption>(container).FirstOrDefault() is { IsEnabled: true, Visibility: Visibility.Visible } option)
            {
                FocusOption(option);
                return;
            }
        }

        FocusOption(null);
    }

    private void FocusOption(BalloonMenuOption? option)
    {
        ActiveOption = option;
        var target = (UIElement?)option ?? this;
        if (FocusMenuElement(target)) return;
        var generation = PresentationGeneration;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (IsExpanded && generation == PresentationGeneration && keyboardOwned) FocusMenuElement(target);
        });
    }

    internal bool CanInvokeOption(BalloonMenuOption option) => IsOptionAvailable(option) && option.IsEnabled &&
        (option.Command is RoutedCommand routed ? routed.CanExecute(option.CommandParameter, option.CommandTarget ?? option) :
            option.Command?.CanExecute(option.CommandParameter) != false);

    internal void PrepareOptionInvocation(BalloonMenuOption option)
    {
        if (ReferenceEquals(option.MenuOwner, this)) CloseMenu(option.IsKeyboardFocused);
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        QueueFocusCheck();
    }

    private void QueueFocusCheck()
    {
        var generation = PresentationGeneration;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (IsExpanded && generation == PresentationGeneration && !OwnsKeyboardFocus) CloseMenu();
        });
    }

    private void AttachPresentationEvents()
    {
        ownerWindow = Window.GetWindow(this);
        if (ownerWindow is not null)
        {
            ownerWindow.Deactivated += OnOwnerDeactivated;
            ownerWindow.LocationChanged += OnOwnerGeometryChanged;
            ownerWindow.SizeChanged += OnOwnerGeometryChanged;
        }
        SizeChanged += OnOwnerGeometryChanged;
        IsVisibleChanged += OnOwnerVisibilityChanged;
        InputManager.Current.PreProcessInput += OnPreProcessInput;
        PresentationSource.AddSourceChangedHandler(this, OnSourceChanged);
    }

    private void DetachPresentationEvents()
    {
        if (ownerWindow is not null)
        {
            ownerWindow.Deactivated -= OnOwnerDeactivated;
            ownerWindow.LocationChanged -= OnOwnerGeometryChanged;
            ownerWindow.SizeChanged -= OnOwnerGeometryChanged;
            ownerWindow = null;
        }
        SizeChanged -= OnOwnerGeometryChanged;
        IsVisibleChanged -= OnOwnerVisibilityChanged;
        InputManager.Current.PreProcessInput -= OnPreProcessInput;
        PresentationSource.RemoveSourceChangedHandler(this, OnSourceChanged);
    }

    private void OnOwnerVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!(bool)e.NewValue) CloseMenu();
    }

    private void OnOwnerDeactivated(object? sender, EventArgs e) => CloseMenu();

    private void OnSourceChanged(object sender, SourceChangedEventArgs e) => CloseMenu();

    private void OnPreProcessInput(object sender, PreProcessInputEventArgs e)
    {
        if (e.StagingItem.Input is MouseButtonEventArgs { ButtonState: MouseButtonState.Pressed } && !IsPointerWithinMenu())
            CloseMenu();
    }

    private void DetachTemplate()
    {
        CloseMenu();
        ReleaseOptions();
        if (popup is not null)
        {
            popup.Closed -= OnPopupClosed;
            popup.CustomPopupPlacementCallback = null;
        }
        if (PresentationRoot is { } root)
        {
            root.LostKeyboardFocus -= OnPopupLostFocus;
            foreach (var property in new[] { DataContextProperty, IsEnabledProperty, FlowDirectionProperty, LanguageProperty })
                BindingOperations.ClearBinding(root, property);
            KeyboardNavigationPolicy.BindSuppressionScope(root, null);
        }
        popup = null;
        surface = null;
        items = null;
    }

    private void SetExpanded(bool expanded)
    {
        if (IsExpanded == expanded) return;
        SetValue(IsExpandedPropertyKey, expanded);
        foreach (var option in PresentedOptions)
        {
            option.CoerceValue(IsHitTestVisibleProperty);
            option.CoerceValue(FocusableProperty);
        }
        (UIElementAutomationPeer.FromElement(this) as BalloonMenuAutomationPeer)?.NotifyExpandedChanged(!expanded, expanded);
        if (expanded) Expanded?.Invoke(this, EventArgs.Empty);
        else Collapsed?.Invoke(this, EventArgs.Empty);
    }
}