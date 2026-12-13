using System.Windows;
using System.Windows.Data;
using System.Windows.Controls;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Interop;
using CommunityToolkit.Mvvm.Messaging;
using Hitbench.Core.Entities;
using Hitbench.Resources.Messages;
using Hitbench.Services.FileSystem;
using Hitbench.Services.Ui;
using Hitbench.Views.Pages;
using Hitbench.ViewModels.Shell.HomePage;
using Hitbench.Resources.CustomControls;
using Hitbench.Views.Popups;
using Hitbench.ViewModels.Shell;
using CommunityToolkit.Mvvm.Input;
using Hitbench.Resources.Helpers;

namespace Hitbench;

public partial class MainWindow : Window, IRecipient<ProjectCreatedMessage>,
    IRecipient<ProjectOpenRequestedMessage>, IRecipient<ProjectCreationFailedMessage>, IRecipient<OHsSampleImportFailedMessage>, IPopupHost
{
    private readonly PopupOverlayHandoffState popupOverlayState = new();
    private readonly DispatcherTimer popupOverlayTimer;
    private int popupHideGeneration;
    private bool popupHandoffPending;
    private static readonly DependencyPropertyKey IsPopupOverlayVisiblePropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsPopupOverlayVisible), typeof(bool), typeof(MainWindow), new PropertyMetadata(false));
    public static readonly DependencyProperty IsPopupOverlayVisibleProperty = IsPopupOverlayVisiblePropertyKey.DependencyProperty;
    public bool IsPopupOverlayVisible => (bool)GetValue(IsPopupOverlayVisibleProperty);

    private readonly Stack<(double Opacity, bool Blur)> popupAppearances = new();
    public static readonly DependencyProperty PopupOverlayUsesBlurProperty = DependencyProperty.Register(nameof(PopupOverlayUsesBlur), typeof(bool), typeof(MainWindow), new PropertyMetadata(true));
    public bool PopupOverlayUsesBlur { get => (bool)GetValue(PopupOverlayUsesBlurProperty); private set => SetValue(PopupOverlayUsesBlurProperty, value); }
    public static readonly DependencyProperty PopupOverlayOpacityProperty = DependencyProperty.Register(nameof(PopupOverlayOpacity), typeof(double), typeof(MainWindow), new PropertyMetadata(0.5));
    public double PopupOverlayOpacity { get => (double)GetValue(PopupOverlayOpacityProperty); private set => SetValue(PopupOverlayOpacityProperty, value); }
    public void ShowPopupOverlay(double opacity, bool useBlur)
    {
        popupAppearances.Push((opacity, useBlur));
        PopupOverlayOpacity = opacity;
        PopupOverlayUsesBlur = useBlur;
        ShowPopupOverlayCore();
    }
    public void ShowPopupOverlay() => ShowPopupOverlay(0.5, true);
    private void ShowPopupOverlayCore()
    {
        CancelBackgroundDrag();
        popupOverlayTimer.Stop();
        popupHandoffPending = false;
        if (popupOverlayState.OnPopupShown() == PopupOverlayHostAction.ShowOverlay)
            SetValue(IsPopupOverlayVisiblePropertyKey, true);
    }

    public void BeginPopupHandoff() => popupHandoffPending = popupOverlayState.ActivePopupCount > 0;

    public void HidePopupOverlay()
    {
        if (popupHandoffPending)
        {
            popupHandoffPending = false;
            HidePopupOverlayForHandoff();
        }
        else
        {
            RestorePopupAppearance();
            if (popupOverlayState.OnPopupHidden() == PopupOverlayHostAction.HideOverlay)
                SetValue(IsPopupOverlayVisiblePropertyKey, false);
        }
    }

    public void HidePopupOverlayForHandoff()
    {
        RestorePopupAppearance();
        if (popupOverlayState.OnPopupHiddenForHandoff(out popupHideGeneration) == PopupOverlayHostAction.DeferHide)
        {
            popupOverlayTimer.Stop();
            popupOverlayTimer.Start();
        }
    }

    private void RestorePopupAppearance()
    {
        if (popupAppearances.Count > 0) popupAppearances.Pop();
        if (popupAppearances.TryPeek(out var appearance)) { PopupOverlayOpacity = appearance.Opacity; PopupOverlayUsesBlur = appearance.Blur; }

    }

    private void OnPopupOverlayTimerTick(object? sender, EventArgs e)
    {
        popupOverlayTimer.Stop();
        if (popupOverlayState.ResolveDeferredHide(popupHideGeneration) == PopupOverlayHostAction.HideOverlay)
            SetValue(IsPopupOverlayVisiblePropertyKey, false);
    }
    private HomePage page;
    private readonly IMessenger messenger;
    private readonly Func<WorkstationPage> createWorkstation;
    private readonly Func<HomePage> createHome;
    private Task returnHome = Task.CompletedTask;
    private bool closeRequested;
    private readonly CancellationTokenSource lifetime = new();
    private Task? loading;
    private bool closed;
    private HomePageVM viewModel;
    private readonly IAppSettingsService settings;
    private readonly DispatcherTimer placementTimer;
    private IInputElement? priorFocus;
    private DispatcherOperation? focusRestore;
    private Task placementSave = Task.CompletedTask;
    private double restoredWidth = 1280;
    private double restoredHeight = 720;
    private int placementVersion;
    private bool placementInitialized;
    private bool placementDirty;
    private bool lastIsMaximized;
    private bool closingForSave;
    private bool closingAfterSave;
    private readonly Action<string> reportError;
    private readonly Action<WindowState> requestWindowState;
    private readonly Func<Window, Size> getWorkArea;
    private readonly double defaultMinWidth;
    private readonly double defaultMinHeight;
    private DispatcherOperation? layoutRefresh;
    private (Size Size, double Header, object? Content, double MinimumWidth, double MinimumHeight)? lastShellLayout;
    internal long SongsLayoutRefreshCount { get; private set; }
    private readonly OHsWindowFrame nativeFrame;
    private readonly Action startDrag;
    private readonly Action<Rect> moveRestoredWindow;
    private readonly Func<bool> isLeftButtonPressed;
    private bool restoringBackgroundDrag;
    private Point? backgroundDragOrigin;
    private Point backgroundGripDips;
    private Size backgroundMaximizedDips;
    private static readonly DependencyPropertyKey IsAcrylicEnabledPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsAcrylicEnabled), typeof(bool), typeof(MainWindow), new PropertyMetadata(false));
    public static readonly DependencyProperty IsAcrylicEnabledProperty = IsAcrylicEnabledPropertyKey.DependencyProperty;
    public bool IsAcrylicEnabled => (bool)GetValue(IsAcrylicEnabledProperty);

    public MainWindow(HomePage page, IMessenger messenger, Func<WorkstationPage> createWorkstation,
        IAppSettingsService settings, Func<HomePage> createHome, OHsThemeService? themeService = null)
        : this(page, messenger, createWorkstation, (HomePageVM)page.DataContext, settings, null, createHome: createHome, themeService: themeService) { }

    internal MainWindow(HomePage page, IMessenger messenger, Func<WorkstationPage> createWorkstation,
        HomePageVM viewModel, IAppSettingsService settings, Action<string>? reportError,
        Action<WindowState>? requestWindowState = null, Func<Window, Size>? getWorkArea = null,
        Func<HomePage>? createHome = null, Action? startDrag = null,
        Action<Rect>? moveRestoredWindow = null, Func<bool>? isLeftButtonPressed = null, OHsThemeService? themeService = null)
    {
        this.reportError = reportError ?? (error => MessageBox.Show(this, error, "Hitbench",
            MessageBoxButton.OK, MessageBoxImage.Error));
        this.requestWindowState = requestWindowState ?? (state =>
        {
            if (state == WindowState.Minimized) SystemCommands.MinimizeWindow(this);
            else if (state == WindowState.Maximized) SystemCommands.MaximizeWindow(this);
            else SystemCommands.RestoreWindow(this);
        });
        this.page = page;
        this.viewModel = viewModel;
        this.messenger = messenger;
        this.createWorkstation = createWorkstation;
        this.createHome = createHome ?? (() => throw new InvalidOperationException("A home-page factory is required to return home."));
        this.settings = settings;
        this.getWorkArea = getWorkArea ?? WindowWorkArea.GetClientSize;
        ThemeService = themeService ?? new OHsThemeService(Application.Current?.Resources ?? new ResourceDictionary(), settings, new UiScheduler(Dispatcher));
        InitializeComponent();
        ShellHeader.OverviewResizeRequested += OnHeaderOverviewResize;
        ShellHeader.OverviewOffsetRequested += OnHeaderOverviewOffset;
        ShellHeader.OverviewNavigationStarted += OnHeaderOverviewNavigationStarted;
        ShellHeader.OverviewNavigationCompleted += OnHeaderOverviewNavigationCompleted;
        sampleDrawerPresentation = new(SampleManagerHost, SampleManagerMotionHost);
        InstrumentalDrawerPresentation = new(InstrumentalDrawerHost, InstrumentalDrawerMotionHost);
        ShellHeader.SetBinding(Hitbench.Views.Shell.OHsShellHeader.CanGoBackProperty,
            new System.Windows.Data.Binding("Content.DataContext.CanGoBack")
            { Source = PageHost, Mode = System.Windows.Data.BindingMode.OneWay });
        popupOverlayTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        { Interval = TimeSpan.FromMilliseconds(200) };
        popupOverlayTimer.Tick += OnPopupOverlayTimerTick;
        nativeFrame = new OHsWindowFrame(this, enabled => SetValue(IsAcrylicEnabledPropertyKey, enabled), themeChanges: ThemeService);
        this.startDrag = startDrag ?? DragMove;
        this.moveRestoredWindow = moveRestoredWindow ?? nativeFrame.MoveRestoredWindow;
        this.isLeftButtonPressed = isLeftButtonPressed ?? (() => Mouse.LeftButton == MouseButtonState.Pressed);
        ShellRoot.MouseMove += OnBackgroundMouseMove;
        ShellRoot.MouseUp += OnBackgroundMouseUp;
        ShellRoot.LostMouseCapture += OnBackgroundLostMouseCapture;
        ComponentDispatcher.EnterThreadModal += OnEnterThreadModal;
        InputManager.Current.PreProcessInput += OnPreProcessInput;
        defaultMinWidth = MinWidth;
        defaultMinHeight = MinHeight;
        placementTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(200)
        };
        placementTimer.Tick += OnPlacementTimerTick;
        DataContext = viewModel;
        PageHost.Content = page;
        viewModel.PropertyChanged += OnStateChanged;
        messenger.Register<ProjectCreatedMessage>(this);
        messenger.Register<ProjectOpenRequestedMessage>(this);
        messenger.Register<ProjectCreationFailedMessage>(this);
        messenger.Register<OHsSampleImportFailedMessage>(this);
        messenger.Register<OHsAudioBusyChangedMessage>(this);
        messenger.Register<OHsWorkstationErrorMessage>(this);
        SizeChanged += OnWindowSizeChanged;
        StateChanged += OnWindowStateChanged;
        LocationChanged += OnLayoutEnvironmentChanged;
        SourceInitialized += OnLayoutEnvironmentChanged;
        LayoutUpdated += OnShellLayoutUpdated;
        DpiChanged += OnWindowDpiChanged;
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
    }

    public string? FatalError => page.FatalError;
    public bool RequiresShutdown => page.RequiresShutdown;

    public Task LoadAsync() => loading ??= LoadPageAsync();

    internal Task ReturnHomeAsync()
    {
        if (!returnHome.IsCompleted) return returnHome;
        if (closed || closingForSave || closeRequested || PageHost.Content is not WorkstationPage workstation)
            return Task.CompletedTask;
        return returnHome = ReturnHomeCoreAsync(workstation);
    }

    private async Task ReturnHomeCoreAsync(WorkstationPage workstation)
    {
        HomePage? next = null;
        try
        {
            if (!await workstation.PrepareToReturnAsync(lifetime.Token) || closed || closeRequested) return;
            await SettleShellDrawersAsync(workstation);
            next = createHome();
            await workstation.DeactivateAsync();
            if (closed || closeRequested) { next.Deactivate(); return; }
            viewModel.PropertyChanged -= OnStateChanged;
            focusRestore?.Abort();
            priorFocus = null;
            page = next;
            viewModel = (HomePageVM)next.DataContext;
            DataContext = viewModel;
            viewModel.PropertyChanged += OnStateChanged;
            SetHeaderPresentationSource(null);
            PageHost.Content = next;
            BindingOperations.ClearBinding(ShellHeader, Hitbench.Views.Shell.OHsShellHeader.ProjectNameProperty);
            ShellHeader.ProjectName = "";
            ShellHeader.IsWorkstationVisible = false;
            MinWidth = defaultMinWidth;
            MinHeight = defaultMinHeight;
            QueueSongsLayout();
            loading = LoadPageAsync();
            await loading;
            if (!closed && page.FatalError is { } error) reportError(error);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { next?.Deactivate(); }
        catch (Exception error)
        {
            if (!ReferenceEquals(PageHost.Content, next)) next?.Deactivate();
            workstation.CancelReturn();
            ShowWorkstationError("Unable to return home", error.Message);
        }
    }

    internal async Task<bool> PrepareProjectForCloseAsync()
    {
        var fromWorkstation = PageHost.Content is WorkstationPage;
        closeRequested = true;
        var settlingShellDrawers = SettleShellDrawersAsync();
        try
        {
            await returnHome;
            await settlingShellDrawers;
            if (PageHost.Content is WorkstationPage workstation)
            {
                await workstation.SettleWorkstationDrawersAsync();
                await DrawerInputCompletion;
                await workstation.FlushSavesAsync();
                await workstation.DeactivateAsync();
            }
            return true;
        }
        catch (Exception error)
        {
            closeRequested = false;
            if (PageHost.Content is WorkstationPage workstation)
            {
                workstation.CancelReturn();
                fromWorkstation = true;
            }
            if (fromWorkstation) ShowWorkstationError("Unable to save project", error.Message);
            else reportError($"Unable to save project: {error.Message}");
            return false;
        }
    }

    public void ApplySettings(AppSettings value)
    {
        restoredWidth = NormalizeDimension(value.RestoredWidth, 1280, MinWidth);
        restoredHeight = NormalizeDimension(value.RestoredHeight, 720, MinHeight);
        Width = restoredWidth;
        Height = restoredHeight;
        lastIsMaximized = value.IsMaximized;
        WindowState = value.IsMaximized ? WindowState.Maximized : WindowState.Normal;
        placementInitialized = true;
        UpdateMaximizeRestoreButton();
    }

    public void Receive(ProjectCreatedMessage message) => OpenWorkstation(message.ProjectPath);

    public void Receive(ProjectOpenRequestedMessage message) => OpenWorkstation(message.ProjectPath);

    private void OpenWorkstation(string projectPath)
    {
        if (closed || closeRequested || closingForSave || !returnHome.IsCompleted || PageHost.Content != page)
            return;
        try
        {
            var workstation = createWorkstation();
            workstation.SetProjectPath(projectPath);
            page.Deactivate();
            PageHost.Content = workstation;
            ShellHeader.SetBinding(Hitbench.Views.Shell.OHsShellHeader.ProjectNameProperty, new Binding(nameof(WorkstationPageVM.ProjectName)) { Source = workstation.DataContext, Mode = BindingMode.OneWay });
            SetHeaderPresentationSource(workstation);
            ShellHeader.IsWorkstationVisible = true;
            MinWidth = defaultMinWidth;
            MinHeight = defaultMinHeight;
        }
        catch (Exception error)
        {
            SetHeaderPresentationSource(PageHost.Content as WorkstationPage);
            ShowWorkstationError("Unable to open workstation", error.Message);
        }
    }

    private WorkstationPage? busyPresentationPage;
    private void SetHeaderPresentationSource(WorkstationPage? workstation)
    {
        BindHeaderPlayback(workstation);
        KeyboardNavigationPolicy.SetSuppressTabNavigation(this, workstation is not null);
        KeyboardNavigationPolicy.SetSuppressTabNavigation(ShellRoot, workstation is not null);
        SetVolumePresentationSource(workstation);
        if (busyPresentationPage is not null) { System.Windows.Data.BindingOperations.ClearBinding(busyPresentationPage, WorkstationPage.IsAudioBusyProperty); System.Windows.Data.BindingOperations.ClearBinding(busyPresentationPage, WorkstationPage.AudioBusyTextProperty); }
        busyPresentationPage = workstation;
        if (workstation is not null) {
            workstation.SetBinding(WorkstationPage.IsAudioBusyProperty, new System.Windows.Data.Binding(nameof(IsAudioBusy)) { Source = this, Mode = System.Windows.Data.BindingMode.OneWay });
            workstation.SetBinding(WorkstationPage.AudioBusyTextProperty, new System.Windows.Data.Binding(nameof(AudioBusyText)) { Source = this, Mode = System.Windows.Data.BindingMode.OneWay });
        }
        RefreshAudioBusyToast();
        System.Windows.Data.BindingOperations.ClearBinding(HeaderVolumeBlurHost, UIElement.EffectProperty);
        System.Windows.Data.BindingOperations.ClearBinding(HeaderWorkstationOverlay, UIElement.VisibilityProperty);
        if (workstation is not null)
        {
            HeaderVolumeBlurHost.SetBinding(UIElement.EffectProperty, new System.Windows.Data.Binding(nameof(WorkstationPage.HeaderBlurEffect))
            { Source = workstation, Mode = System.Windows.Data.BindingMode.OneWay });
            HeaderWorkstationOverlay.SetBinding(UIElement.VisibilityProperty, new System.Windows.Data.Binding(nameof(WorkstationPage.IsHeaderDimmed))
            {
                Source = workstation,
                Mode = System.Windows.Data.BindingMode.OneWay,
                Converter = (System.Windows.Data.IValueConverter)FindResource("BoolToVisibilityConverter")
            });
        }
    }

    public void Receive(OHsSampleImportFailedMessage message)
    {
        if (!closed && PageHost.Content == page) reportError(message.Error);
    }

    public void Receive(ProjectCreationFailedMessage message)
    {
        if (!closed && PageHost.Content == page)
            reportError(message.Error);
    }

    private async Task LoadPageAsync()
    {
        try { await page.LoadAsync(lifetime.Token); }
        catch (OperationCanceledException) when (!closed)
        {
            // Navigation owns the cancellation of unfinished home-page loading.
        }
        finally
        {
            if (closed)
                lifetime.Dispose();
        }
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == WindowStateProperty) CancelBackgroundDrag();
        if (e.Property == IsAudioBusyProperty || e.Property == IsPopupOverlayVisibleProperty || e.Property == IsBlockingDrawerVisibleProperty) RefreshUpdateInteraction();
    }

    protected override void OnClosed(EventArgs e)
    {
        AcceptUpdateClose();
        StopUpdates();
        SetHeaderPresentationSource(null);
        sampleDrawerPresentation.ClearFocusRestore?.Invoke();
        InstrumentalDrawerPresentation.ClearFocusRestore?.Invoke();
        CancelBackgroundDrag();
        ComponentDispatcher.EnterThreadModal -= OnEnterThreadModal;
        ShellRoot.MouseMove -= OnBackgroundMouseMove;
        ShellRoot.MouseUp -= OnBackgroundMouseUp;
        ShellRoot.LostMouseCapture -= OnBackgroundLostMouseCapture;
        InputManager.Current.PreProcessInput -= OnPreProcessInput;
        closed = true;
        popupOverlayTimer.Stop();
        popupOverlayTimer.Tick -= OnPopupOverlayTimerTick;
        nativeFrame.Dispose();
        placementTimer.Stop();
        placementTimer.Tick -= OnPlacementTimerTick;
        SizeChanged -= OnWindowSizeChanged;
        StateChanged -= OnWindowStateChanged;
        LocationChanged -= OnLayoutEnvironmentChanged;
        SourceInitialized -= OnLayoutEnvironmentChanged;
        LayoutUpdated -= OnShellLayoutUpdated;
        DpiChanged -= OnWindowDpiChanged;
        SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
        layoutRefresh?.Abort();
        focusRestore?.Abort();
        viewModel.PropertyChanged -= OnStateChanged;
        messenger.UnregisterAll(this);
        ClearAudioBusy();
        WorkstationErrorToasts.Clear();
        lifetime.Cancel();
        page.Deactivate();
        if (loading is null || loading.IsCompleted)
            lifetime.Dispose();
        base.OnClosed(e);
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || closingAfterSave ||
            updateClosePrepared ||
            (!placementDirty && placementSave.IsCompleted && returnHome.IsCompleted &&
             (PageHost.Content is not WorkstationPage workstationPage || !workstationPage.HasPendingSaves))) return;
        e.Cancel = true;
        if (closingForSave) return;
        closingForSave = true;
        placementTimer.Stop();
        if (!await PrepareProjectForCloseAsync())
        {
            closingForSave = false;
            return;
        }
        try
        {
            await placementSave;
            placementTimer.Stop();
            if (placementDirty)
                await settings.SaveWindowPlacementAsync(lastIsMaximized, restoredWidth, restoredHeight,
                    lifetime.Token);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            Trace.TraceError("Window placement save failed during close: {0}", error);
        }
        finally
        {
            placementDirty = false;
            closingAfterSave = true;
            await Dispatcher.Yield(DispatcherPriority.Background);
            Close();
        }
    }

    private static double NormalizeDimension(double value, double fallback, double minimum) =>
        Math.Max(minimum, double.IsFinite(value) && value > 0 ? value : fallback);

    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        QueueSongsLayout();
        RecordWindowSize(ActualWidth, ActualHeight);
    }

    private void OnLayoutEnvironmentChanged(object? sender, EventArgs e) => QueueSongsLayout();
    private (Size, double, object?, double, double) GetShellLayout() =>
        (ShellRoot.RenderSize, ShellLayout.RowDefinitions[0].ActualHeight,
            PageHost.Content, page.MinWidth, page.MinHeight);
    private void OnShellLayoutUpdated(object? sender, EventArgs e)
    {
        if (lastShellLayout != GetShellLayout()) QueueSongsLayout();
    }
    private void OnWindowDpiChanged(object sender, DpiChangedEventArgs e) => QueueSongsLayout();
    private void OnSystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.ClientAreaAnimation))
            WorkstationErrorToasts.ApplyMotionPreference();
        QueueSongsLayout();
    }

    private void QueueSongsLayout()
    {
        if (closed || PageHost.Content != page || layoutRefresh?.Status == DispatcherOperationStatus.Pending) return;
        layoutRefresh = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (closed || PageHost.Content != page || page.ActualWidth <= 0) return;
            var size = getWorkArea(this);
            SongsLayoutRefreshCount++;
            if (size.IsEmpty || size.Width <= 0 || size.Height <= 0) return;
            // Named shell content uses a border and a header row. Measure their public layout values.
            var root = ShellRoot;
            var grid = ShellLayout;
            var header = grid.RowDefinitions[0].ActualHeight;
            page.UpdateSongsLayout(new Size(size.Width, Math.Max(0, size.Height - header)));
            var width = Math.Max(defaultMinWidth, page.MinWidth + root.BorderThickness.Left + root.BorderThickness.Right);
            var height = Math.Max(defaultMinHeight, page.MinHeight + header + root.BorderThickness.Top + root.BorderThickness.Bottom);
            if (Math.Abs(MinWidth - width) > .01) MinWidth = width;
            if (Math.Abs(MinHeight - height) > .01) MinHeight = height;
            lastShellLayout = GetShellLayout();
        }));
    }

    internal void RecordWindowSize(double width, double height)
    {
        if (!placementInitialized || closed || restoringBackgroundDrag || WindowState != WindowState.Normal) return;
        restoredWidth = width;
        restoredHeight = height;
        QueuePlacementSave();
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        QueueSongsLayout();
        RecordWindowState(ActualWidth, ActualHeight);
    }

    internal void RecordWindowState(double width, double height)
    {
        UpdateMaximizeRestoreButton();
        if (!placementInitialized || closed || WindowState == WindowState.Minimized) return;
        lastIsMaximized = WindowState == WindowState.Maximized;
        if (!lastIsMaximized && !restoringBackgroundDrag)
        {
            restoredWidth = width;
            restoredHeight = height;
        }
        QueuePlacementSave();
    }

    private void QueuePlacementSave()
    {
        placementDirty = true;
        placementVersion++;
        placementTimer.Stop();
        placementTimer.Start();
    }

    private async void OnPlacementTimerTick(object? sender, EventArgs e)
    {
        placementTimer.Stop();
        if (!placementDirty || !placementSave.IsCompleted) return;
        var version = placementVersion;
        placementSave = SavePlacementAsync(version, lastIsMaximized, restoredWidth, restoredHeight);
        await placementSave;
    }

    private async Task SavePlacementAsync(int version, bool isMaximized, double width, double height)
    {
        try
        {
            await settings.SaveWindowPlacementAsync(isMaximized, width, height, lifetime.Token);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            Trace.TraceError("Window placement save failed: {0}", error);
        }
        finally
        {
            if (version == placementVersion) placementDirty = false;
            else if (!closed && !closingForSave) placementTimer.Start();
        }
    }

    private void OnBackgroundMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject origin ||
            !nativeFrame.TryGetDragGeometry(out var cursor, out var bounds, out var dpiX, out var dpiY)) return;
        e.Handled = HandleBackgroundMouseDown(origin, e.ClickCount, e.LeftButton == MouseButtonState.Pressed,
            cursor, bounds, dpiX, dpiY);
    }

    internal bool HandleBackgroundMouseDown(DependencyObject originalSource, int clickCount, bool leftPressed,
        Point cursorPixels, Rect currentPixels, double dpiX, double dpiY)
    {
        CancelBackgroundDrag();
        if (!ReferenceEquals(originalSource, ShellRoot) || !leftPressed || !CanDragBackground) return false;
        if (clickCount == 2) { ToggleMaximizeRestore(); return true; }
        if (WindowState == WindowState.Maximized)
        {
            backgroundDragOrigin = cursorPixels;
            backgroundGripDips = new Point((cursorPixels.X - currentPixels.X) / dpiX, (cursorPixels.Y - currentPixels.Y) / dpiY);
            backgroundMaximizedDips = new Size(currentPixels.Width / dpiX, currentPixels.Height / dpiY);
            if (PresentationSource.FromVisual(ShellRoot) is not null) ShellRoot.CaptureMouse();
            return true;
        }
        BeginBackgroundDrag(cursorPixels, currentPixels, dpiX, dpiY);
        return true;
    }

    private bool CanDragBackground => !closed && !IsAudioBusy && !viewModel.IsInteractionBlocked &&
        !IsPopupOverlayVisible && !IsBlockingDrawerVisible && volumePresentationPage?.IsVolumeOverlayOpen != true && !ComponentDispatcher.IsThreadModal;

    private void BeginBackgroundDrag(Point cursorPixels, Rect currentPixels, double dpiX, double dpiY)
    {
        var maximized = WindowState == WindowState.Maximized;
        var restored = maximized ? OHsWindowFrame.GetRestoreBounds(cursorPixels, backgroundGripDips, backgroundMaximizedDips,
            new Size(restoredWidth, restoredHeight), dpiX, dpiY) : Rect.Empty;
        restoringBackgroundDrag = true;
        try
        {
            // DragMove needs restoration completed; SystemCommands.RestoreWindow queues it for later.
            WindowState = WindowState.Normal;
            if (maximized && !restored.IsEmpty) moveRestoredWindow(restored);
        }
        finally { restoringBackgroundDrag = false; }
        if (isLeftButtonPressed()) startDrag();
    }

    internal bool HandleBackgroundMouseMove(bool leftPressed, Point cursorPixels, Rect currentPixels,
        double dpiX, double dpiY)
    {
        if (backgroundDragOrigin is not { } origin) return false;
        if (!leftPressed || !CanDragBackground || WindowState != WindowState.Maximized || dpiX <= 0 || dpiY <= 0)
        {
            CancelBackgroundDrag();
            return false;
        }
        if (Math.Abs(cursorPixels.X - origin.X) / dpiX <= SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(cursorPixels.Y - origin.Y) / dpiY <= SystemParameters.MinimumVerticalDragDistance) return false;
        CancelBackgroundDrag();
        BeginBackgroundDrag(cursorPixels, currentPixels, dpiX, dpiY);
        return true;
    }

    internal void CancelBackgroundDrag()
    {
        backgroundDragOrigin = null;
        if (ShellRoot is not null && ReferenceEquals(Mouse.Captured, ShellRoot)) ShellRoot.ReleaseMouseCapture();
    }

    private void OnBackgroundMouseMove(object sender, MouseEventArgs e)
    {
        if (backgroundDragOrigin is null) return;
        if (!nativeFrame.TryGetDragGeometry(out var cursor, out var bounds, out var dpiX, out var dpiY))
        {
            CancelBackgroundDrag();
            return;
        }
        if (HandleBackgroundMouseMove(e.LeftButton == MouseButtonState.Pressed, cursor, bounds, dpiX, dpiY))
            e.Handled = true;
    }

    private void OnBackgroundMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left) CancelBackgroundDrag();
    }

    private void OnBackgroundLostMouseCapture(object sender, MouseEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, ShellRoot)) CancelBackgroundDrag();
    }

    private void OnEnterThreadModal(object? sender, EventArgs e) => CancelBackgroundDrag();

    private async void OnGoBackClick(object sender, RoutedEventArgs e)
    {
        if (!IsAudioBusy) await ReturnHomeAsync();
    }

    private void OnPreProcessInput(object sender, PreProcessInputEventArgs e)
    {
        if (ComponentDispatcher.IsThreadModal || !HandleWorkstationInput(IsActive, e.StagingItem.Input, Keyboard.Modifiers)) return;
        e.StagingItem.Input.Handled = true;
        e.Cancel();
    }

    internal bool HandleWorkstationInput(bool isActive, InputEventArgs input, ModifierKeys modifiers)
    {
        if (input.Handled) return false;
        var origin = input.OriginalSource as DependencyObject;
        if (isActive && !IsPopupOverlayVisible && PageHost.Content is WorkstationPage volumePage && input is MouseButtonEventArgs &&
            (input.RoutedEvent == Mouse.PreviewMouseDownEvent || input.RoutedEvent == Mouse.MouseDownEvent) && volumePage.HandleVolumeOverlayPointerDown(origin)) return true;
        if (input is KeyEventArgs key && (input.RoutedEvent == Keyboard.KeyDownEvent || input.RoutedEvent == Keyboard.PreviewKeyDownEvent))
            return HandleWindowKeyDown(isActive, key.Key == Key.System ? key.SystemKey : key.Key, modifiers,
                key.IsRepeat, origin ?? Keyboard.FocusedElement as DependencyObject);
        if (input is MouseWheelEventArgs wheel && (input.RoutedEvent == Mouse.MouseWheelEvent || input.RoutedEvent == Mouse.PreviewMouseWheelEvent))
            return HandleWindowMouseWheel(isActive, modifiers, wheel.Delta, origin ?? Mouse.DirectlyOver as DependencyObject);
        return false;
    }

    internal bool HandleWindowKeyDown(bool isActive, Key key, ModifierKeys modifiers, bool isRepeat,
        DependencyObject? origin)
    {
        if (!isActive || IsPopupOverlayVisible || IsAudioBusy || IsBlockingDrawerVisible || PageHost.Content is not WorkstationPage workstationPage) return false;
        if (workstationPage.IsMarkerModeTransitionActive) return true;
        origin = workstationPage.ResolveInputOrigin(origin);
        if (key == Key.F8 && modifiers == ModifierKeys.None)
            return workstationPage.HandlePlaybackKey(key, modifiers, isRepeat, origin);
        if (key == Key.V && modifiers == ModifierKeys.Alt && InstrumentalDrawerHost.Content is OHsInstrumentalArrangementDrawer activePiano)
            activePiano.TryPrepareClose();
        if (workstationPage.HandleVolumeShortcut(key, modifiers, origin) || workstationPage.IsVolumeOverlayOpen) return true;
        if (ShellHeader.HandleOverviewNavigationKey(key, modifiers, origin)) return true;
        if (key == Key.F2 && modifiers == ModifierKeys.None && SampleManagerHost.Content is ManageSamplesDrawer samples)
        {
            if (!isRepeat) DrawerInputCompletion = ObserveDrawerInputAsync(RequestSampleManagerCloseAsync(samples));
            return true;
        }
        if (IsDrawerOrigin(origin))
        {
            if (InstrumentalDrawerHost.Content is OHsInstrumentalArrangementDrawer piano && IsDrawerOrigin(origin, piano))
                return HandleInstrumentalDrawerKey(piano, workstationPage, key, modifiers, isRepeat, origin);
            if (InstrumentalDrawerHost.Content is OHsKeysMappingDrawer keys && IsDrawerOrigin(origin, keys) && key == Key.F2 && modifiers == ModifierKeys.None && !OHsInstrumentalArrangementDrawer.IsTextInput(origin) && workstationPage.DataContext is WorkstationPageVM vm)
            { if (!isRepeat && vm.ManageSamplesCommand.CanExecute(null)) DrawerInputCompletion = ObserveDrawerInputAsync(vm.ManageSamplesCommand.ExecuteAsync(null)); return true; }
            return false;
        }

        return workstationPage.HandlePlaybackKey(key, modifiers, isRepeat, origin);
    }

    internal Task DrawerInputCompletion { get; private set; } = Task.CompletedTask;
    private async Task ObserveDrawerInputAsync(Task operation)
    {
        try { await operation; }
        catch (OperationCanceledException) { }
        catch (Exception error) { System.Diagnostics.Trace.TraceError("Drawer input failed: {0}", error); }
    }
    private bool HandleInstrumentalDrawerKey(OHsInstrumentalArrangementDrawer drawer, WorkstationPage page,
        Key key, ModifierKeys modifiers, bool isRepeat, DependencyObject? origin)
    {
        if (OHsInstrumentalArrangementDrawer.IsTextInput(origin)) return false;
        if (drawer.HandleEditorShortcut(key, modifiers, isRepeat, origin)) return true;
        if (key == Key.E && modifiers == ModifierKeys.Control)
            return page.HandlePlaybackKey(key, modifiers, isRepeat, origin);
        if (page.DataContext is not WorkstationPageVM vm) return false;
        if (key == Key.F && modifiers == ModifierKeys.None)
        { if (!isRepeat && vm.CanToggleScrollWithMarker) vm.ScrollWithMarker = !vm.ScrollWithMarker; return true; }
        IAsyncRelayCommand? command = (key, modifiers) switch
        {
            (Key.Space, ModifierKeys.None) => vm.PlayPauseCommand,
            (Key.Space, ModifierKeys.Shift) => vm.StopCommand,
            (Key.Left, ModifierKeys.None) => vm.PreviousGridLineCommand,
            (Key.Right, ModifierKeys.None) => vm.NextGridLineCommand,
            (Key.Left, ModifierKeys.Control) => vm.PreviousWholeBeatCommand,
            (Key.Right, ModifierKeys.Control) => vm.NextWholeBeatCommand,
            (Key.Home or Key.End, ModifierKeys.Control) => vm.SeekCommand,
            (Key.F2, ModifierKeys.None) => vm.ManageSamplesCommand,
            _ => null
        };
        if (command is null) return false;
        object? parameter = key is Key.Home or Key.End ? (key == Key.Home ? TimeSpan.Zero : vm.Waveform?.Duration ?? TimeSpan.Zero) : null;
        if (!isRepeat && command.CanExecute(parameter)) DrawerInputCompletion = ObserveDrawerInputAsync(command.ExecuteAsync(parameter));
        return true;
    }

    internal bool HandleWindowMouseWheel(bool isActive, ModifierKeys modifiers, int delta,
        DependencyObject? origin = null)
    {
        if (WorkstationErrorToasts.ContainsDetail(origin)) return false;
        if (!isActive || IsPopupOverlayVisible || IsAudioBusy || IsBlockingDrawerVisible || PageHost.Content is not WorkstationPage workstationPage) { (PageHost.Content as WorkstationPage)?.Timeline.ResetWheel(); return false; }
        if (workstationPage.IsMarkerModeTransitionActive) return true;
        if (modifiers == ModifierKeys.Alt || workstationPage.IsVolumeOverlayOpen)
        {
            if (!workstationPage.IsVolumeOverlayOpen && InstrumentalDrawerHost.Content is OHsInstrumentalArrangementDrawer activePiano)
                activePiano.TryPrepareClose();
            return workstationPage.HandleContextWheel(modifiers, delta, origin);
        }
        if (IsDrawerOrigin(origin) && modifiers != (ModifierKeys.Control | ModifierKeys.Alt)) { workstationPage.Timeline.ResetWheel(); return false; }

        return workstationPage.HandleContextWheel(modifiers, delta, origin);
    }

    internal void OnWindowDeactivated(object? sender, EventArgs e)
    {
        CancelBackgroundDrag();
        if (PageHost.Content is WorkstationPage workstation) workstation.DismissVolumeOverlay();
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => requestWindowState(WindowState.Minimized);

    private void OnMaximizeRestoreClick(object sender, RoutedEventArgs e) => ToggleMaximizeRestore();

    private void ToggleMaximizeRestore()
    {
        if (WindowState == WindowState.Maximized)
            requestWindowState(WindowState.Normal);
        else requestWindowState(WindowState.Maximized);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);

    private void UpdateMaximizeRestoreButton()
    {
        if (!IsInitialized) return;
        ShellHeader.IsMaximized = WindowState == WindowState.Maximized;
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        RefreshUpdateInteraction();
        if (viewModel.IsInteractionBlocked) CancelBackgroundDrag();
        if (e.PropertyName != nameof(HomePageVM.IsInteractionBlocked) || closed) return;
        if (viewModel.IsInteractionBlocked)
        {
            priorFocus = Keyboard.FocusedElement;
            Keyboard.ClearFocus();
        }
        else
        {
            focusRestore = Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (!closed && viewModel.CanInteract && PageHost.Content == page &&
                    priorFocus is FrameworkElement { IsVisible: true, IsEnabled: true } element &&
                    page.IsAncestorOf(element))
                    Keyboard.Focus(element);
                priorFocus = null;
            }));
        }
    }
}
