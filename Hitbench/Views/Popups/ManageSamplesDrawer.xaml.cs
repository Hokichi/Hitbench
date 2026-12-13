using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Hitbench.Resources.Helpers;
using System.Windows.Media;
using System.Windows.Data;
using System.ComponentModel;
using Hitbench.Resources.CustomControls;
using Hitbench.Resources.DataModels;
using Hitbench.ViewModels.Popups;

namespace Hitbench.Views.Popups;

public partial class ManageSamplesDrawer : UserControl,IOHsShellDrawer
{
    private readonly ManageSamplesPopupVM viewModel;
    private BalloonButton? editAction;
    private SampleManagementEntry? editingRow;
    private SampleManagementEntry? focusRestoreRow;

    public ManageSamplesDrawer(ManageSamplesPopupVM viewModel)
    {
        InitializeComponent(); this.viewModel = viewModel; DataContext = viewModel;
        InitializeSampleDrag();
        viewModel.PropertyChanged += OnEditingChanged;
        ((ObjectDataProvider)Resources["OHsManageSamplesOwner"]).ObjectInstance = this;
        Loaded += OnDrawerLoaded;
        Unloaded += OnDrawerUnloaded;
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
    }

    protected override Size MeasureOverride(Size constraint)
    {
        UpdateSectionLayout();
        return base.MeasureOverride(constraint);
    }

    private void UpdateSectionLayout()
    {
        SetSection(SkinSectionRow, SkinDefaultsExpander, SkinDefaultRows);
        SetSection(MapsetSectionRow, MapsetSamplesExpander, MapsetSampleRows);
        SetSection(ProjectSectionRow, ProjectSamplesExpander, SampleRows);
        static void SetSection(RowDefinition row, Expander section, ItemsControl items)
        {
            var height = section.Visibility == Visibility.Visible && section.IsExpanded && items.HasItems
                ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
            if (row.Height != height) row.Height = height;
        }
    }

    private void OnSectionLayoutChanged(object sender, RoutedEventArgs e) => InvalidateMeasure();
    private void OnSectionVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) => InvalidateMeasure();
    private void OnSectionCollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => InvalidateMeasure();

    public event EventHandler? CloseRequested;
    public bool CanDismiss => viewModel.CanClose;
    public bool TryPrepareClose() => CanDismiss;

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        if (viewModel.CanClose) CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnSharedWaveformRequested(object? sender, EventArgs e) { if (sender is FrameworkElement element) OnWaveformRowLoaded(element, new RoutedEventArgs()); }
    private async void OnWaveformRowLoaded(object sender, RoutedEventArgs e)
    {
        try { if (sender is FrameworkElement { DataContext: SampleManagementEntry row }) await viewModel.LoadWaveformAsync(row); }
        catch (Exception error) { System.Diagnostics.Trace.TraceWarning("Sample waveform presentation failed: {0}", error.Message); }
    }
    private void OnWaveformRowChanged(object sender, DependencyPropertyChangedEventArgs e)
    { if (sender is FrameworkElement { IsLoaded: true }) OnWaveformRowLoaded(sender, new RoutedEventArgs()); }
    private void OnEditActionClick(object sender, RoutedEventArgs e)
    {
        if (sender is BalloonMenuOption option) editAction = option.MenuOwner;
    }

    private void OnDrawerLoaded(object sender, RoutedEventArgs e)
    {
        viewModel.PropertyChanged -= OnEditingChanged;
        viewModel.PropertyChanged += OnEditingChanged;
        viewModel.Entries.CollectionChanged -= OnSectionCollectionChanged;
        viewModel.MapsetEntries.CollectionChanged -= OnSectionCollectionChanged;
        viewModel.SkinDefaultEntries.CollectionChanged -= OnSectionCollectionChanged;
        viewModel.Entries.CollectionChanged += OnSectionCollectionChanged;
        viewModel.MapsetEntries.CollectionChanged += OnSectionCollectionChanged;
        viewModel.SkinDefaultEntries.CollectionChanged += OnSectionCollectionChanged;
        InvalidateMeasure();
        editingRow = viewModel.ActiveEdit;
        focusRestoreRow = null;
    }
    private void OnDrawerUnloaded(object sender, RoutedEventArgs e)
    {
        viewModel.Entries.CollectionChanged -= OnSectionCollectionChanged;
        viewModel.MapsetEntries.CollectionChanged -= OnSectionCollectionChanged;
        viewModel.SkinDefaultEntries.CollectionChanged -= OnSectionCollectionChanged;
        viewModel.PropertyChanged -= OnEditingChanged;
    }
    private void OnEditingChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ManageSamplesPopupVM.ActiveEdit))
        {
            focusRestoreRow = viewModel.ActiveEdit is null ? editingRow : null;
            editingRow = viewModel.ActiveEdit;
            if (editingRow is not null && WorkstationFocusPolicy.FindPolicy(this) is not null)
                Dispatcher.BeginInvoke(new Action(OpenRenameEditor));
        }

        if (focusRestoreRow is not { } row || !viewModel.CanClose) return;
        focusRestoreRow = null;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,
            new Action(() => RestoreRowAction(row)));
    }
    private void RestoreRowAction(SampleManagementEntry row)
    {
        if (!IsLoaded || !viewModel.CanClose) return;
        var action = editAction is { IsEnabled: true } && ReferenceEquals(editAction.DataContext, row)
            ? editAction : Descendants(this).OfType<BalloonMenu>().FirstOrDefault(button => ReferenceEquals(button.DataContext, row));
        editAction = null;
        if (action is { IsEnabled: true, IsVisible: true }) WorkstationFocusPolicy.SelectTarget(action);
    }

    private void OnEditorVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (WorkstationFocusPolicy.FindPolicy(this) is not null) return;
        if (sender is TextBox { IsVisible: true } input)
            Dispatcher.BeginInvoke(new Action(() => { if (input.IsVisible && input.IsEnabled) { input.Focus(); input.SelectAll(); } }));
    }

    private bool renameEditorOpen;
    internal Func<OHsDrawerTextEditorPopup, bool?>? PresentTextEditor { get; set; }

    private void OpenRenameEditor()
    {
        var policy = WorkstationFocusPolicy.FindPolicy(this);
        if (renameEditorOpen || policy is null || viewModel.ActiveEdit is null) return;
        var owner = Window.GetWindow(this);
        if (PresentTextEditor is null && (!IsLoaded || owner?.IsActive != true)) return;
        renameEditorOpen = true;
        try
        {
            var popup = new OHsDrawerTextEditorPopup("Sample filename stem", viewModel.DraftStem,
                async _ =>
                {
                    await HandleEnterAsync();
                    return viewModel.ActiveEdit is null;
                },
                (Style)FindResource("OHsManageSamplesEditorStyle"),
                new Binding(nameof(ManageSamplesPopupVM.DraftStem))
                {
                    Source = viewModel, Mode = BindingMode.TwoWay,
                    UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged, ValidatesOnNotifyDataErrors = true
                },
                new Binding(nameof(ManageSamplesPopupVM.RenameFeedbackText)) { Source = viewModel, Mode = BindingMode.OneWay })
                { Owner = owner, FlowDirection = FlowDirection, DataContext = viewModel };
            var accepted = PresentTextEditor is { } present ? present(popup) : popup.ShowDialog();
            if (accepted != true && viewModel.CancelEditCommand.CanExecute(null))
                viewModel.CancelEditCommand.Execute(null);
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceError("Sample rename editor failed: {0}", error);
            if (viewModel.CancelEditCommand.CanExecute(null)) viewModel.CancelEditCommand.Execute(null);
        }
        finally
        {
            renameEditorOpen = false;
            policy.RestoreAfterPopup(owner);
        }
    }

    internal bool HandleEscape()
    {
        if (viewModel.IsBusy) return true;
        if (viewModel.ActiveEdit is not null)
        {
            if (viewModel.CancelEditCommand.CanExecute(null)) viewModel.CancelEditCommand.Execute(null);
        }
        else if (viewModel.CanClose) CloseRequested?.Invoke(this, EventArgs.Empty);
        return true;
    }

    internal Task HandleEnterAsync() => viewModel.CommitRenameCommand.CanExecute(null)
        ? viewModel.CommitRenameCommand.ExecuteAsync(null) : Task.CompletedTask;

    protected override async void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.None && WorkstationFocusPolicy.FindPolicy(this) is { } policy &&
            policy.InteractionTarget is BalloonMenu menu && !menu.IsExpanded)
        {
            if (e.Key is Key.Down or Key.Space)
            {
                if (!e.IsRepeat) menu.OpenMenu(true);
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Enter && menu.DataContext is SampleManagementEntry row &&
                viewModel.EditCommand.CanExecute(row))
            {
                e.Handled = true;
                if (!e.IsRepeat) await viewModel.EditCommand.ExecuteAsync(row);
                return;
            }
        }
        if (e.Key == Key.Escape) { e.Handled = HandleEscape(); return; }
        if (e.Key == Key.Enter && viewModel.ActiveEdit is not null)
        {
            e.Handled = true;
            try { await HandleEnterAsync(); }
            catch (Exception error) { System.Diagnostics.Trace.TraceError("Sample edit failed: {0}", error); }
            return;
        }
        if (Keyboard.Modifiers == ModifierKeys.None && HandleSampleNavigation(e.Key)) { e.Handled = true; return; }
        base.OnPreviewKeyDown(e);
    }

    private bool HandleSampleNavigation(Key key)
    {
        if (key == Key.F6)
        {
            var targets = Descendants(this).OfType<Control>()
                .Where(c => c.IsVisible && c.IsEnabled && c.Focusable)
                .Where(c => viewModel.ActiveEdit is null
                    ? c is ButtonBase or BalloonControl
                    : c is TextBox || c is BalloonButton button &&
                        (ReferenceEquals(button.Command, viewModel.CommitRenameCommand) ||
                         ReferenceEquals(button.Command, viewModel.CancelEditCommand)))
                .ToArray();
            if (targets.Length == 0) return true;
            var policy = WorkstationFocusPolicy.FindPolicy(this);
            var current = Array.FindIndex(targets, c => policy is null
                ? c.IsKeyboardFocusWithin : ReferenceEquals(policy.InteractionTarget, c));
            var target = targets[(current + 1) % targets.Length];
            if (policy is null) target.Focus();
            else policy.SetTarget(target);
            return true;
        }
        if (viewModel.ActiveEdit is not null ||
            key is not (Key.Up or Key.Down or Key.Home or Key.End) || ActiveTextInput()) return false;
        var origin = WorkstationFocusPolicy.FindPolicy(this)?.InteractionTarget;
        var list = new[] { SkinDefaultRows, MapsetSampleRows, SampleRows }
            .FirstOrDefault(l => l.IsKeyboardFocusWithin || DependencyObjectTree.IsDescendantOf(origin, l));
        if (list is null || list.Items.Count == 0) return false;
        var active = Descendants(list).OfType<OHsSampleRow>()
            .FirstOrDefault(r => r.IsKeyboardFocusWithin || DependencyObjectTree.IsDescendantOf(origin, r));
        var index = active is null ? 0 : list.Items.IndexOf(active.DataContext);
        index = key switch { Key.Home => 0, Key.End => list.Items.Count - 1,
            Key.Up => Math.Max(0, index - 1), _ => Math.Min(list.Items.Count - 1, index + 1) };
        return FocusSampleRow(list, index);
    }
    private bool ActiveTextInput() => Descendants(this).OfType<TextBoxBase>().Any(t => t.IsKeyboardFocusWithin);
    internal bool FocusSampleRow(ItemsControl list, int index)
    {
        if (index < 0 || index >= list.Items.Count) return false;
        list.UpdateLayout();
        Descendants(list).OfType<VirtualizingPanel>().FirstOrDefault()?.BringIndexIntoViewPublic(index);
        list.UpdateLayout();
        if (list.ItemContainerGenerator.ContainerFromIndex(index) is not DependencyObject container) return false;
        return Descendants(container).OfType<OHsSampleRow>().FirstOrDefault()?.FocusPreview() == true ||
            Descendants(container).OfType<BalloonMenu>().FirstOrDefault()?.Focus() == true;
    }

    public void FocusInitialAction()
    {
        SampleRows.UpdateLayout();
        var action = Descendants(SampleRows).OfType<BalloonButton>().FirstOrDefault(b => b.IsEnabled);
        WorkstationFocusPolicy.SelectTarget(action ?? AddNewSampleButton);
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Descendants(VisualTreeHelper.GetChild(root, i))) yield return child;
    }
}
