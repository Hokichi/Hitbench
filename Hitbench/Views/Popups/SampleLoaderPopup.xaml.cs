using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Hitbench.Resources.CustomControls;
using Hitbench.Resources.DataModels;
using Hitbench.Resources.Helpers;
using Hitbench.Services.Ui;
using Hitbench.ViewModels.Popups;

namespace Hitbench.Views.Popups;

public partial class SampleLoaderPopup : BasePopup
{
    private readonly SampleLoaderPopupVM viewModel;
    private readonly Action<bool> completeDialog;
    private readonly Func<Window, Size> getWorkArea;
    private Window? sizingOwner;
    private bool deactivated;
    public static readonly DependencyProperty ActivePaneProperty = DependencyProperty.Register(nameof(ActivePane), typeof(OHsSampleBrowserPane), typeof(SampleLoaderPopup), new PropertyMetadata(OHsSampleBrowserPane.Browse, (d, _) => ((SampleLoaderPopup)d).UpdateBrowserLayout(((SampleLoaderPopup)d).Width)));
    public OHsSampleBrowserPane ActivePane { get => (OHsSampleBrowserPane)GetValue(ActivePaneProperty); set => SetValue(ActivePaneProperty, value); }
    private static readonly DependencyPropertyKey IsNarrowLayoutPropertyKey = DependencyProperty.RegisterReadOnly(nameof(IsNarrowLayout), typeof(bool), typeof(SampleLoaderPopup), new PropertyMetadata(false));
    public static readonly DependencyProperty IsNarrowLayoutProperty = IsNarrowLayoutPropertyKey.DependencyProperty;
    public bool IsNarrowLayout => (bool)GetValue(IsNarrowLayoutProperty);
    private static readonly DependencyPropertyKey IsShortLayoutPropertyKey = DependencyProperty.RegisterReadOnly(nameof(IsShortLayout), typeof(bool), typeof(SampleLoaderPopup), new PropertyMetadata(false));
    public static readonly DependencyProperty IsShortLayoutProperty = IsShortLayoutPropertyKey.DependencyProperty;
    public bool IsShortLayout => (bool)GetValue(IsShortLayoutProperty);
    internal void UpdateBrowserLayout(double availableWidth)
    {
        if (BrowserPane is null || BasketPane is null) return;
        if (viewModel.IsFolderSelection && ActivePane != OHsSampleBrowserPane.Browse) SetCurrentValue(ActivePaneProperty, OHsSampleBrowserPane.Browse);
        var narrow = availableWidth < 800 && !viewModel.IsFolderSelection;
        var shortLayout = Height < 480;
        SetValue(IsShortLayoutPropertyKey, shortLayout);
        SetValue(IsNarrowLayoutPropertyKey, narrow);
        BasketColumn.Width = new GridLength(viewModel.IsFolderSelection ? 0 : Math.Min(280, availableWidth * .3));
        FooterActionColumn.Width = viewModel.ShowFolderAudioFiles ? GridLength.Auto : BasketColumn.Width;
        PaneSelector.Visibility = narrow ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetColumn(BasketPane, narrow ? 1 : 2);
        Grid.SetColumnSpan(BasketPane, narrow ? 2 : 1);
        Grid.SetColumnSpan(BrowserPane, narrow || viewModel.IsFolderSelection ? 2 : 1);
        BrowserPane.Visibility = !narrow || ActivePane == OHsSampleBrowserPane.Browse ? Visibility.Visible : Visibility.Collapsed;
        BasketPane.Visibility = !viewModel.IsFolderSelection && (!narrow || ActivePane == OHsSampleBrowserPane.SelectedSamples) ? Visibility.Visible : Visibility.Collapsed;
    }
    internal bool HandlePaneShortcut(Key key, ModifierKeys modifiers)
    {
        if (key != Key.F6 || modifiers != ModifierKeys.None) return false;
        if (GetNextFolderPreviewFocusTarget(Keyboard.FocusedElement as UIElement) is { } target)
        {
            target.Focus();
            return true;
        }
        if (!IsNarrowLayout) return false;
        ActivePane = ActivePane == OHsSampleBrowserPane.Browse ? OHsSampleBrowserPane.SelectedSamples : OHsSampleBrowserPane.Browse;
        (ActivePane == OHsSampleBrowserPane.Browse ? DirectoryContents : SelectedSamplesList).Focus(); return true;
    }
    internal UIElement? GetNextFolderPreviewFocusTarget(UIElement? focused)
    {
        if (!viewModel.ShowFolderAudioFiles) return null;
        UIElement[] targets = [DirectoryContents, PreviewWaveform, AutoPlayCheckBox, ImportButton];
        var index = Array.FindIndex(targets, target => focused is not null &&
            (ReferenceEquals(target, focused) || target.IsAncestorOf(focused)));
        return targets.Skip(index + 1).Concat(targets.Take(index + 1))
            .FirstOrDefault(target => target.IsVisible && target.IsEnabled && target.Focusable);
    }
    private DispatcherOperation? initialFocus;
    private bool navigationHadFocus;
    private int lastAnnouncedCount = -1;
    private bool isScrubbing;
    private bool isSelectingFileRow;
    private SampleBrowserEntry? scrubbingFile;
    public IReadOnlyList<string> Result { get; private set; } = Array.Empty<string>();

    public SampleLoaderPopup(SampleLoaderPopupVM viewModel) : this(viewModel, null, null)
    {
    }

    internal SampleLoaderPopup(SampleLoaderPopupVM viewModel, Action<bool>? completeDialog,
        Func<Window, Size>? getWorkArea = null)
    {
        InitializeComponent();
        this.viewModel = viewModel;
        this.completeDialog = completeDialog ?? (accepted => DialogResult = accepted);
        this.getWorkArea = getWorkArea ?? WindowWorkArea.GetClientSize;
        DataContext = viewModel;
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        viewModel.PropertyChanged += OnBrowserStateChanged;
        Loaded += OnPopupLoaded;
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (GetTemplateChild("PART_CloseButton") is UIElement close)
        {
            KeyboardNavigationPolicy.SetAllowTabNavigation(close, false);
            KeyboardNavigation.SetIsTabStop(close, false);
        }
    }

    protected override double RequestedOverlayOpacity => 0.58;
    protected override bool RequestedOverlayBlur => false;

    protected override bool ShouldBubbleApplicationClose => false;

    public async Task InitializeAsync(SamplePickerContext context, CancellationToken token)
    {
        sizingOwner = Owner;
        if (sizingOwner is not null) sizingOwner.SizeChanged += OnOwnerSizeChanged;
        DpiChanged += OnPopupDpiChanged;
        UpdateSize();
        await viewModel.InitializeAsync(context, token);
        RefreshBreadcrumbPresentation();
    }

    public Task InitializeAsync(CancellationToken token) => InitializeAsync((string?)null, token);

    public async Task InitializeAsync(string? initialDirectory, CancellationToken token)
    {
        sizingOwner = Owner;
        if (sizingOwner is not null) sizingOwner.SizeChanged += OnOwnerSizeChanged;
        DpiChanged += OnPopupDpiChanged;
        UpdateSize();
        await viewModel.InitializeAsync(initialDirectory, token);
        RefreshBreadcrumbPresentation();
    }

    public async Task DeactivateAsync()
    {
        if (deactivated) return;
        deactivated = true;
        initialFocus?.Abort();
        Loaded -= OnPopupLoaded;
        viewModel.PropertyChanged -= OnBrowserStateChanged;
        DpiChanged -= OnPopupDpiChanged;
        if (sizingOwner is not null) sizingOwner.SizeChanged -= OnOwnerSizeChanged;
        await viewModel.DeactivateAsync();
    }

    private static readonly DependencyPropertyKey IsCompactLayoutPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsCompactLayout), typeof(bool), typeof(SampleLoaderPopup), new PropertyMetadata(false));

    public static readonly DependencyProperty IsCompactLayoutProperty = IsCompactLayoutPropertyKey.DependencyProperty;
    public bool IsCompactLayout => (bool)GetValue(IsCompactLayoutProperty);

    private async void OnLocationSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LocationList.SelectedItem is SampleBrowserLocation location && !ReferenceEquals(location, viewModel.ActiveLocation))
        {
            await HandleInteractionAsync(() => viewModel.NavigateLocationCommand.ExecuteAsync(location));
            if (!deactivated) LocationList.SetCurrentValue(Selector.SelectedItemProperty, viewModel.ActiveLocation);
        }
    }

    private bool activatingBasket;

    private async void OnBasketSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (activatingBasket || e.AddedItems.OfType<SampleBrowserEntry>().FirstOrDefault() is not { } entry || ReferenceEquals(entry, viewModel.SelectedFile)) return;
        activatingBasket = true;
        try { await HandleInteractionAsync(() => viewModel.ActivateSelectedCommand.ExecuteAsync(entry)); }
        finally { activatingBasket = false; }
    }

    private async void OnBasketKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || SelectedSamplesList.SelectedItem is not SampleBrowserEntry entry) return;
        e.Handled = true;
        await HandleInteractionAsync(() => viewModel.ActivateSelectedCommand.ExecuteAsync(entry));
    }

    private void OnRemoveSelectedClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: SampleBrowserEntry entry }) return;
        var index = SelectedSamplesList.Items.IndexOf(entry);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (deactivated) return;
            if (SelectedSamplesList.Items.Count > 0 && SelectedSamplesList.ItemContainerGenerator.ContainerFromIndex(Math.Clamp(index, 0, SelectedSamplesList.Items.Count - 1)) is ListBoxItem next) next.Focus();
            else SelectedSamplesList.Focus();
        });
    }

    private void UpdateSize()
    {
        var available = getWorkArea(sizingOwner ?? this);
        var ownerWidth = sizingOwner?.ActualWidth ?? 0;
        var ownerHeight = sizingOwner?.ActualHeight ?? 0;
        Width = ConstrainSize(1200, available.Width, ownerWidth);
        Height = ConstrainSize(640, available.Height, ownerHeight);
        var compact = Width < 1040;
        SetValue(IsCompactLayoutPropertyKey, compact);
        LocationColumn.Width = new GridLength(compact ? 0 : 184);
        UpdateBrowserLayout(Width);
    }

    private static double ConstrainSize(double preferred, double workArea, double owner)
    {
        var result = preferred;
        if (double.IsFinite(workArea) && workArea > 0) result = Math.Min(result, workArea);
        if (double.IsFinite(owner) && owner > 0) result = Math.Min(result, owner);
        return result;
    }

    private void OnOwnerSizeChanged(object sender, SizeChangedEventArgs e) => UpdateSize();

    private void OnPopupDpiChanged(object sender, DpiChangedEventArgs e) => UpdateSize();

    private void OnPopupLoaded(object sender, RoutedEventArgs e) => initialFocus = Dispatcher.BeginInvoke(
        DispatcherPriority.Input, new Action(() => { if (!deactivated) DirectoryContents.Focus(); }));

    internal Task HandleWaveformKeyAsync(Key key)
    {
        if (!viewModel.CanSeek) return Task.CompletedTask;
        var position = key switch { Key.Left => viewModel.PlaybackPositionSeconds - .01, Key.Right => viewModel.PlaybackPositionSeconds + .01, Key.Home => 0, Key.End => viewModel.PlaybackDurationSeconds, _ => double.NaN };
        return double.IsNaN(position) ? Task.CompletedTask : viewModel.SeekAsync(position);
    }
    private async void OnPreviewWaveformKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Left or Key.Right or Key.Home or Key.End)) return;
        e.Handled = true; await HandleInteractionAsync(() => HandleWaveformKeyAsync(e.Key));
    }
    internal void BeginWaveformScrub()
    {
        if (!viewModel.CanSeek) return;
        isScrubbing = true; scrubbingFile = viewModel.SelectedFile;
        BindingOperations.ClearBinding(PreviewWaveform, WaveformView.PositionProperty);
    }
    internal void UpdateWaveformScrub(double seconds)
    {
        if (isScrubbing) PreviewWaveform.Position = TimeSpan.FromSeconds(Math.Clamp(seconds,0,viewModel.PlaybackDurationSeconds));
    }
    internal async Task CompleteWaveformScrubAsync()
    {
        if (!isScrubbing) return;
        var position = PreviewWaveform.Position.TotalSeconds;
        isScrubbing = false;
        try { if (ReferenceEquals(scrubbingFile,viewModel.SelectedFile)) await viewModel.SeekAsync(position); }
        finally { scrubbingFile = null; PreviewWaveform.SetBinding(WaveformView.PositionProperty,new Binding(nameof(SampleLoaderPopupVM.PlaybackPosition)) { Mode = BindingMode.OneWay }); }
    }
    private void OnWaveformSeekMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!viewModel.CanSeek) return;
        BeginWaveformScrub(); PreviewWaveform.Focus();
        if (PreviewWaveform.GetPositionAt(e.GetPosition(PreviewWaveform).X) is { } position) UpdateWaveformScrub(position.TotalSeconds);
        PreviewWaveform.CaptureMouse(); e.Handled = true;
    }
    private void OnPreviewWaveformMouseMove(object sender, MouseEventArgs e)
    {
        if (isScrubbing && e.LeftButton == MouseButtonState.Pressed && PreviewWaveform.GetPositionAt(e.GetPosition(PreviewWaveform).X) is { } position) UpdateWaveformScrub(position.TotalSeconds);
    }
    private async void OnPreviewWaveformMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!isScrubbing) return;
        PreviewWaveform.ReleaseMouseCapture(); e.Handled = true;
        await HandleInteractionAsync(CompleteWaveformScrubAsync);
    }

    private void OnBrowserStateChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SampleLoaderPopupVM.IsFolderSelection)) UpdateBrowserLayout(Width);
        if (e.PropertyName == nameof(SampleLoaderPopupVM.SelectionAnnouncement) && lastAnnouncedCount != viewModel.CheckedCount)
        {
            lastAnnouncedCount = viewModel.CheckedCount;
            System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(SelectedCount)?.RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
        }
        if (e.PropertyName != nameof(SampleLoaderPopupVM.IsNavigating)) return;
        if (!viewModel.IsNavigating) RefreshBreadcrumbPresentation();
        if (viewModel.IsNavigating)
            navigationHadFocus |= DirectoryContents.IsKeyboardFocusWithin || DirectoryBreadcrumbs.IsKeyboardFocusWithin;
        else if (navigationHadFocus)
        {
            navigationHadFocus = false;
            initialFocus = Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => { if (!deactivated) DirectoryContents.Focus(); }));
        }
    }

    private void OnBreadcrumbWidthChanged(object sender, SizeChangedEventArgs e) => RefreshBreadcrumbPresentation();

    internal static int GetFirstVisibleBreadcrumb(IReadOnlyList<double> actionWidths, double availableWidth, double overflowWidth, double separatorWidth)
    {
        if (actionWidths.Count == 0 || actionWidths.Sum() + (actionWidths.Count - 1) * separatorWidth <= availableWidth) return 0;
        var start = actionWidths.Count;
        var used = overflowWidth + separatorWidth;
        while (start > 0)
        {
            var candidate = actionWidths[start - 1] + (start < actionWidths.Count ? separatorWidth : 0);
            if (start < actionWidths.Count && used + candidate > availableWidth) break;
            used += candidate;
            start--;
        }
        return start;
    }

    private void RefreshBreadcrumbPresentation()
    {
        if (deactivated) return;
        var all = viewModel.Breadcrumbs.ToArray();
        var width = (EarlierFolders.Parent as FrameworkElement)?.ActualWidth ?? 0;
        if (width <= 0) width = 400;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var widths = all.Select(item => new FormattedText(item.Name, Language.GetSpecificCulture(), FlowDirection,
            new Typeface((FontFamily)FindResource(item.IsCurrent ? "Bold" : "Regular"), FontStyles.Normal,
                item.IsCurrent ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal), 12, Brushes.White, dpi).Width + 24).ToArray();
        var start = GetFirstVisibleBreadcrumb(widths, width, 36, 16);
        DirectoryBreadcrumbs.ItemsSource = all.Skip(start).ToArray();
        EarlierFolders.Visibility = start > 0 ? Visibility.Visible : Visibility.Collapsed;
        var menu = EarlierFolders.ContextMenu;
        menu.Items.Clear();
        var itemStyle = (Style)FindResource("OHsActionMenuItemStyle");
        foreach (var breadcrumb in all.Take(start))
        {
            var action = new MenuItem
            {
                Header = breadcrumb.Name,
                Command = viewModel.NavigateCommand,
                CommandParameter = breadcrumb.FullPath,
                Style = itemStyle,
                IsTabStop = false
            };
            KeyboardNavigationPolicy.SetAllowTabNavigation(action, false);
            System.Windows.Automation.AutomationProperties.SetName(action, breadcrumb.Name);
            menu.Items.Add(action);
        }
    }

    private async void OnContentsSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (isSelectingFileRow) return;
        if (DirectoryContents.SelectedItem is SampleBrowserEntry entry)
            await HandleInteractionAsync(() => viewModel.SelectAsync(entry));
    }

    private async void OnContentsKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && DirectoryContents.SelectedItem is SampleBrowserEntry rangeEnd)
        {
            e.Handled = true;
            await HandleInteractionAsync(() => viewModel.SetRangeCheckedAsync(rangeEnd, true));
            return;
        }
        if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None && DirectoryContents.SelectedItem is SampleBrowserEntry file && !file.IsDirectory)
        {
            e.Handled = true;
            if (viewModel.ShowFolderAudioFiles)
            {
                if (!e.IsRepeat && ReferenceEquals(viewModel.SelectedFile, file) && viewModel.TogglePreviewCommand.CanExecute(null))
                    await HandleInteractionAsync(() => viewModel.TogglePreviewCommand.ExecuteAsync(null));
                return;
            }
            viewModel.SetRangeAnchor(file);
            await HandleInteractionAsync(() => viewModel.SetCheckedAsync(file, !file.IsChecked));
            return;
        }
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None) return;
        e.Handled = true;
        await HandleInteractionAsync(ActivateSelectedEntryAsync);
    }

    internal Task ActivateSelectedEntryAsync() => DirectoryContents.SelectedItem is SampleBrowserEntry entry
        ? entry.IsDirectory ? viewModel.NavigateCommand.ExecuteAsync(entry.FullPath) : viewModel.SetCheckedAsync(entry, true)
        : Task.CompletedTask;

    private async void OnEntryRowMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled || e.OriginalSource is not DependencyObject source ||
            !ReferenceEquals(sender, GetEntryRow(source))) return;
        e.Handled = true;
        await HandleEntryRowClickAsync(source, e.ClickCount, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
    }

    internal Task HandleEntryRowClickAsync(DependencyObject source, int clickCount, bool extendRange = false)
    {
        if (deactivated || clickCount is not (1 or 2) || GetEntryRow(source) is not { DataContext: SampleBrowserEntry entry } row)
            return Task.CompletedTask;
        isSelectingFileRow = true;
        try
        {
            row.Focus();
            row.SetCurrentValue(ListBoxItem.IsSelectedProperty, true);
        }
        finally { isSelectingFileRow = false; }
        if (entry.IsDirectory) return HandleInteractionAsync(() => clickCount == 2 ? viewModel.NavigateCommand.ExecuteAsync(entry.FullPath) : viewModel.SelectAsync(entry));
        if (viewModel.ShowFolderAudioFiles)
            return HandleInteractionAsync(() => clickCount == 2 ? viewModel.SelectAsync(entry) : viewModel.ActivateFileAsync(entry));
        if (extendRange) return HandleInteractionAsync(() => viewModel.SetRangeCheckedAsync(entry, true));
        viewModel.SetRangeAnchor(entry);
        return HandleInteractionAsync(() => clickCount == 2
            ? viewModel.SetCheckedAsync(entry, true) : viewModel.ActivateFileAsync(entry));
    }

    private ListBoxItem? GetEntryRow(DependencyObject source)
    {
        for (DependencyObject? current = source; current is not null; current = DependencyObjectTree.GetParent(current))
        {
            if (current is ToggleButton) return null;
            if (current is ListBoxItem row)
                return row is { IsEnabled: true, DataContext: SampleBrowserEntry } &&
                    DependencyObjectTree.IsDescendantOf(row, DirectoryContents) ? row : null;
        }
        return null;
    }

    private async void OnFileCheckClick(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: SampleBrowserEntry entry } checkbox) return;
        e.Handled = true;
        var value = checkbox.IsChecked == true;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) await HandleInteractionAsync(() => viewModel.SetRangeCheckedAsync(entry, value));
        else { viewModel.SetRangeAnchor(entry); await HandleInteractionAsync(() => viewModel.SetCheckedAsync(entry, value)); }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (HandlePaneShortcut(e.Key, Keyboard.Modifiers)) { e.Handled = true; return; }
        if (e.Key == Key.Tab) { e.Handled = true; return; }
        base.OnPreviewKeyDown(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None &&
            e.OriginalSource is not BalloonButton && e.OriginalSource is not TextBox && e.OriginalSource is not ListBoxItem && e.OriginalSource is not CheckBox &&
            e.OriginalSource is not Slider && e.OriginalSource is not Thumb &&
            e.OriginalSource is not System.Windows.Controls.Primitives.ToggleButton)
        {
            e.Handled = true;
            OnImportClick(ImportButton, e);
        }
    }

    private async void OnImportClick(object sender, RoutedEventArgs e)
    {
        if (!viewModel.CanImport) return;
        await HandleInteractionAsync(async () =>
        {
            var paths = await viewModel.ConfirmAsync();
            if (paths.Count == 0 || deactivated) return;
            Result = paths;
            completeDialog(true);
        });
    }

    protected override void OnCloseButtonClick()
    {
        Result = Array.Empty<string>();
        completeDialog(false);
    }

    private async Task HandleInteractionAsync(Func<Task> action)
    {
        try { if (!deactivated) await action(); }
        catch (OperationCanceledException) { }
        catch (Exception error) { if (!deactivated) viewModel.DirectoryError = error.Message; }
    }
}
