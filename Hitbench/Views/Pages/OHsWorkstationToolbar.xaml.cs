using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Hitbench.Resources.CustomControls;

namespace Hitbench.Views.Pages;

public partial class OHsWorkstationToolbar : UserControl
{
    public event Action<bool>? MarkerModeRequested;
    internal event Action? StopDoubleClickRequested;
    private bool stopPointerStarted;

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
        Unloaded += (_, _) =>
        {
            CloseMenus();
            stopPointerStarted = false;
        };
        IsEnabledChanged += (_, _) => { if (!IsEnabled) CloseMenus(); };
        DataContextChanged += (_, _) => CloseMenus();
    }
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
        var target = (UIElement)ProjectActionsButton;
        FocusManager.SetFocusedElement(FocusManager.GetFocusScope(target), target);
        return target.Focus();
    }

}
