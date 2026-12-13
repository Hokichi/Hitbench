using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Hitbench.Resources.CustomControls;
using Hitbench.Resources.DataModels;
using Hitbench.Resources.Helpers;
using Hitbench.Services.Ui;
using Hitbench.ViewModels.Popups;

namespace Hitbench.Views.Popups;

public partial class OHsBeatmapImportPopup : BasePopup
{
    private readonly OHsBeatmapImportPopupVM viewModel;
    private readonly Action<bool> complete;
    private bool completed;

    public OHsBeatmapImportPopup(OHsBeatmapImportPopupVM viewModel, Action<bool>? complete = null)
    {
        this.viewModel = viewModel;
        this.complete = complete ?? (accepted => DialogResult = accepted);
        InitializeComponent();
        DataContext = viewModel;
        if (viewModel.IsWarning)
        {
            Height = double.NaN;
            SizeToContent = SizeToContent.Height;
            TrackList.Visibility = Visibility.Collapsed;
            ConfirmAction.ButtonText = "Continue";
            ConfirmAction.ButtonIcon = (Geometry)FindResource("Check");
            AutomationProperties.SetName(ConfirmAction, "Continue");
        }
        else WarningBody.Visibility = Visibility.Collapsed;

        Loaded += (_, _) =>
        {
            RefreshWorkArea();
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (IsVisible) (GetKeyboardTarget(Key.Home) ?? CancelAction).Focus();
            });
        };
        DpiChanged += (_, _) => RefreshWorkArea();
        LocationChanged += (_, _) => RefreshWorkArea();
    }

    protected override bool ShouldBubbleApplicationClose => false;
    protected override void OnCloseButtonClick() => TryComplete(false);

    private void RefreshWorkArea()
    {
        var area = WindowWorkArea.GetClientSize(this);
        if (area.IsEmpty || area.Width <= 0 || area.Height <= 0) return;
        MaxWidth = area.Width;
        MaxHeight = area.Height;
    }

    internal void TryComplete(bool accepted)
    {
        if (completed || accepted && !viewModel.CanConfirm) return;
        completed = true;
        complete(accepted);
    }

    private void OnCancel(object sender, RoutedEventArgs e) => TryComplete(false);
    private void OnConfirm(object sender, RoutedEventArgs e) => TryComplete(true);

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (HandleKey(e.Key, e.OriginalSource as DependencyObject, Keyboard.Modifiers))
            e.Handled = true;
        else
            base.OnPreviewKeyDown(e);
    }

    internal bool HandleKey(Key key, DependencyObject? origin = null, ModifierKeys modifiers = ModifierKeys.None)
    {
        if (key == Key.F6 && modifiers == ModifierKeys.Shift) key = Key.Up;
        else if (modifiers != ModifierKeys.None) return false;
        else if (key == Key.F6) key = Key.Down;
        switch (key)
        {
            case Key.Escape:
                TryComplete(false);
                return true;
            case Key.Enter:
                TryComplete(!DependencyObjectTree.IsDescendantOf(origin, CancelAction));
                return true;
            case Key.Up or Key.Down or Key.Home or Key.End:
                GetKeyboardTarget(key, origin)?.Focus();
                return true;
            default:
                return false;
        }
    }

    internal FrameworkElement? GetKeyboardTarget(Key key, DependencyObject? origin = null)
    {
        var row = DependencyObjectTree.FindAncestor<CheckBox>(origin)?.DataContext as OHsBeatmapImportRow;
        var rowCount = viewModel.IsWarning ? 1 : viewModel.Rows.Count;
        var count = rowCount + (viewModel.CanConfirm ? 2 : 1);
        var position = row is null ? -1 : TrackList.Items.IndexOf(row);
        if (viewModel.IsWarning && DependencyObjectTree.IsDescendantOf(origin, NeverShowAgainCheck)) position = 0;
        if (DependencyObjectTree.IsDescendantOf(origin, CancelAction)) position = rowCount;
        if (DependencyObjectTree.IsDescendantOf(origin, ConfirmAction)) position = rowCount + 1;
        var target = key switch
        {
            Key.Home => 0,
            Key.End when rowCount > 0 => rowCount - 1,
            Key.End => count - 1,
            Key.Up => position < 0 ? count - 1 : (position + count - 1) % count,
            _ => (position + 1) % count
        };
        if (target == rowCount) return CancelAction;
        if (target > rowCount) return ConfirmAction;
        return viewModel.IsWarning ? NeverShowAgainCheck : RealizeTrack(target);
    }

    private CheckBox? RealizeTrack(int index)
    {
        TrackList.ApplyTemplate();
        TrackList.UpdateLayout();
        if (TrackList.ItemContainerGenerator.ContainerFromIndex(index) is null)
        {
            FindVisualChild<VirtualizingPanel>(TrackList)?.BringIndexIntoViewPublic(index);
            TrackList.UpdateLayout();
        }
        return TrackList.ItemContainerGenerator.ContainerFromIndex(index) is { } container
            ? FindVisualChild<CheckBox>(container)
            : null;
    }

    private static T? FindVisualChild<T>(DependencyObject element) where T : DependencyObject
    {
        if (element is T match) return match;
        foreach (var child in DependencyObjectTree.GetChildren(element))
            if (FindVisualChild<T>(child) is { } found) return found;
        return null;
    }
}
