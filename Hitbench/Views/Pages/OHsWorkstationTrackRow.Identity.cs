using System.Windows;
using System.Windows.Input;
namespace Hitbench.Views.Pages;
public partial class OHsWorkstationTrackRow
{
    private void OnTrackIdentityPointerDown(object sender, MouseButtonEventArgs e)
    {
        if (Track is { } track && ViewModel is { } owner) owner.SelectedTrack = track;
    }
    private void OnTrackIdentityClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (IsTrackDragPreview || Track is not { } track || ViewModel is not { } owner ||
            !owner.ToggleTrackCollapsedCommand.CanExecute(track)) return;

        owner.SelectedTrack = track;
        owner.ToggleTrackCollapsedCommand.Execute(track);
    }
}
