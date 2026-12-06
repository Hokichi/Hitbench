using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Hitbench.Resources.CustomControls;
using Hitbench.Resources.Helpers;
using Hitbench.Services.Ui;
using Hitbench.ViewModels.Popups;
namespace Hitbench.Views.Popups;

public partial class OHsExportPopup : BasePopup
{
    private readonly OHsExportPopupVM viewModel;
    private readonly Action<bool> completeDialog;
    private readonly DependencyPropertyDescriptor inputError;
    private readonly Func<CancellationToken, Task<bool>> confirmCancellation;
    private CancellationTokenSource? pendingConfirmation;
    private bool? pendingCompletion;
    private int optionsTransition;
    private bool optionsExpanded = true;
    private bool completing;
    public OHsExportPopup(OHsExportPopupVM viewModel) : this(viewModel, null) { }
    internal OHsExportPopup(OHsExportPopupVM viewModel, Action<bool>? completeDialog,
        Func<CancellationToken, Task<bool>>? confirmCancellation = null)
    {
        InitializeComponent(); this.viewModel = viewModel; DataContext = viewModel;
        this.completeDialog = completeDialog ?? (accepted => DialogResult = accepted);
        this.confirmCancellation = confirmCancellation ?? ShowCancelConfirmationAsync;
        var work = SystemParameters.WorkArea;
        MaxWidth = Math.Max(1, work.Width - 48);
        MaxHeight = Math.Max(1, work.Height - 48);
        Width = Math.Min(648, MaxWidth);
        SizeToContent = SizeToContent.Height;
        inputError = DependencyPropertyDescriptor.FromProperty(NumericUpDown.HasInputErrorProperty, typeof(NumericUpDown));
        inputError.AddValueChanged(StartingIndexInput, OnIndexErrorChanged);
        viewModel.Completed += OnCompleted;
        viewModel.PropertyChanged += OnExportStateChanged;
        StartingIndexInput.Loaded += OnIndexLoaded;
        DiffNameInput.Loaded += OnNameLoaded;
        Loaded += (_, _) => RefreshWorkArea();
        LocationChanged += (_, _) => RefreshWorkArea();
        DpiChanged += (_, _) => RefreshWorkArea();
        Closed += (_, _) => Detach();
    }
    protected override bool ShouldBubbleApplicationClose => false;
    protected override bool RecenterOnSizeChange => false;

    private void RefreshWorkArea()
    {
        if (WindowWorkArea.GetBounds(this) is { } workArea) ApplyWorkArea(workArea);
    }

    internal void ApplyWorkArea(Rect workArea)
    {
        if (!double.IsFinite(Top) || workArea.IsEmpty) return;
        MaxHeight = Math.Max(1, Math.Min(workArea.Height - 48, workArea.Bottom - Top - 24));
    }
    private void OnIndexLoaded(object sender, RoutedEventArgs e)
    {
        StartingIndexInput.ApplyTemplate();
        if (StartingIndexInput.Template.FindName("PART_TextBox", StartingIndexInput) is TextBox editor)
        { KeyboardNavigationPolicy.SetAllowTabNavigation(editor, true); KeyboardNavigation.SetIsTabStop(editor, true); }
    }
    private void OnNameLoaded(object sender, RoutedEventArgs e) { DiffNameInput.Focus(); DiffNameInput.SelectAll(); }
    private void OnIndexErrorChanged(object? sender, EventArgs e) => viewModel.SetIndexInputError(StartingIndexInput.HasInputError);
    private void OnCompleted(bool accepted)
    {
        if (pendingConfirmation is { } confirmation)
        {
            pendingCompletion = accepted;
            confirmation.Cancel();
            return;
        }

        FinishCompletion(accepted);
    }

    private void FinishCompletion(bool accepted)
    {
        completing = true;
        pendingCompletion = null;
        completeDialog(accepted);
    }

    private void OnExportStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(OHsExportPopupVM.IsBusy)) return;
        if (!viewModel.IsBusy) pendingConfirmation?.Cancel();
        if (completing || pendingCompletion.HasValue) return;
        SetOptionsExpanded(!viewModel.IsBusy, SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast);
    }

    private void OnOptionsToggleClick(object sender, RoutedEventArgs e) => ToggleOptions();

    private void ToggleOptions()
    {
        if (viewModel.IsBusy)
            SetOptionsExpanded(!optionsExpanded, SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast);
    }

    internal void SetOptionsExpanded(bool expanded, bool animate)
    {
        optionsExpanded = expanded;
        var name = expanded ? "Collapse export options" : "Expand export options";
        OptionsToggle.ButtonIcon = FindResource(expanded ? "AngleUp" : "AngleDown");
        OptionsToggle.ToolTip = $"{name} (Alt+O)";
        AutomationProperties.SetName(OptionsToggle, name);
        var transition = ++optionsTransition;
        var current = ExportOptions.ActualHeight;
        var finalCap = expanded ? double.PositiveInfinity : 0;
        if (!animate)
        {
            ExportOptions.MaxHeight = finalCap;
            ExportOptions.BeginAnimation(MaxHeightProperty, null);
            return;
        }

        ExportOptionsScroll.Measure(new Size(Math.Max(0, ExportBody.ActualWidth), double.PositiveInfinity));
        // The popup's work-area cap constrains the options row independently of this transition.
        var target = expanded ? ExportOptionsScroll.DesiredSize.Height : 0;
        var animation = new DoubleAnimation(current, target, TimeSpan.FromMilliseconds(160))
        {
            EasingFunction = new QuadraticEase { EasingMode = expanded ? EasingMode.EaseOut : EasingMode.EaseIn }
        };
        animation.Completed += (_, _) =>
        {
            if (transition != optionsTransition) return;
            ExportOptions.MaxHeight = finalCap;
            ExportOptions.BeginAnimation(MaxHeightProperty, null);
        };
        ExportOptions.BeginAnimation(MaxHeightProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }

    internal async Task HandleExportEscapeAsync(bool isRepeat)
    {
        if (isRepeat || !viewModel.CanCancelExport || pendingConfirmation is not null) return;
        var attempt = viewModel.AttemptId;
        using var confirmation = new CancellationTokenSource();
        pendingConfirmation = confirmation;
        try
        {
            if (await confirmCancellation(confirmation.Token) && !confirmation.IsCancellationRequested &&
                viewModel.AttemptId == attempt && viewModel.CanCancelExport)
                viewModel.RequestCancelExport();
        }
        catch (OperationCanceledException) when (confirmation.IsCancellationRequested) { }
        finally
        {
            pendingConfirmation = null;
            if (pendingCompletion is { } accepted)
                _ = Dispatcher.InvokeAsync(() => FinishCompletion(accepted), DispatcherPriority.Normal);
        }
    }

    private Task<bool> ShowCancelConfirmationAsync(CancellationToken token)
    {
        if (token.IsCancellationRequested) return Task.FromResult(false);
        var dialog = new OHsMessageBoxPopup("Cancel this export?", "Export", MessageBoxButton.OKCancel,
            MessageBoxImage.Warning, destructiveConfirmation: true, destructiveButtonText: "Cancel export",
            destructiveButtonAutomationName: "Cancel export", destructiveButtonIconKey: "Ban",
            cancelButtonText: "Keep exporting", useArrowKeysForConfirmation: true)
        { Owner = this, FlowDirection = FlowDirection };
        using var registration = token.Register(() =>
        {
            _ = dialog.Dispatcher.InvokeAsync(() =>
            {
                if (!dialog.IsVisible) return;
                dialog.BeginAnimation(OpacityProperty, null);
                dialog.DialogResult = false;
            }, DispatcherPriority.Normal);
        });
        if (!token.IsCancellationRequested) dialog.ShowDialog();
        return Task.FromResult(dialog.Result == MessageBoxResult.OK);
    }
    protected override void OnCloseButtonClick() => viewModel.RequestClose();
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!completing) { e.Cancel = true; Dispatcher.BeginInvoke(new Action(viewModel.RequestClose)); }
        base.OnClosing(e);
    }
    protected override async void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && (SingleFormatInput.IsDropDownOpen || MixedFormatInput.IsDropDownOpen)) return;
        if (e.Key == Key.Escape && (viewModel.IsBusy || e.IsRepeat))
        {
            e.Handled = true;
            await HandleExportEscapeAsync(e.IsRepeat);
            return;
        }
        if (e.Key == Key.System && e.SystemKey == Key.O && Keyboard.Modifiers == ModifierKeys.Alt && viewModel.IsBusy)
        {
            e.Handled = true;
            if (!e.IsRepeat) ToggleOptions();
            return;
        }
        base.OnPreviewKeyDown(e);
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && viewModel.ExportCommand.CanExecute(null))
        { e.Handled = true; viewModel.ExportCommand.Execute(null); }
    }
    internal void Detach()
    {
        inputError.RemoveValueChanged(StartingIndexInput, OnIndexErrorChanged);
        pendingConfirmation?.Cancel();
        viewModel.PropertyChanged -= OnExportStateChanged;
        viewModel.Completed -= OnCompleted; StartingIndexInput.Loaded -= OnIndexLoaded; DiffNameInput.Loaded -= OnNameLoaded;
    }
}
