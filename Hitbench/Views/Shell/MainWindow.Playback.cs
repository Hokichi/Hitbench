using System.Windows;
using System.Windows.Data;
using Hitbench.ViewModels.Shell;
using Hitbench.Views.Pages;

using Hitbench.Views.Shell;

namespace Hitbench;

public partial class MainWindow
{
    private WorkstationPage? headerPlaybackPage;
    private double? pendingHeaderSeek;
    private Task headerSeekCompletion = Task.CompletedTask;
    private bool headerSeekRunning;
    internal Task HeaderSeekCompletion => headerSeekCompletion;
    private void BindHeaderPlayback(WorkstationPage? page)
    {
        headerPlaybackPage = page;
        pendingHeaderSeek = null;
        ShellHeader.CancelPlaybackScrub();
        foreach (var property in new[] { OHsShellHeader.PlaybackPositionSecondsProperty, OHsShellHeader.PlaybackDurationSecondsProperty, OHsShellHeader.CanSeekPlaybackProperty }) BindingOperations.ClearBinding(ShellHeader, property);
        if (page?.DataContext is not WorkstationPageVM vm)
        { ShellHeader.CanSeekPlayback = false; ShellHeader.PlaybackPositionSeconds = ShellHeader.PlaybackDurationSeconds = 0; return; }
        ShellHeader.SetBinding(OHsShellHeader.PlaybackPositionSecondsProperty, new Binding("DisplayPosition.TotalSeconds") { Source = vm, Mode = BindingMode.OneWay });
        ShellHeader.SetBinding(OHsShellHeader.PlaybackDurationSecondsProperty, new Binding("Waveform.Duration.TotalSeconds") { Source = vm, Mode = BindingMode.OneWay, FallbackValue = 0d });
        ShellHeader.SetBinding(OHsShellHeader.CanSeekPlaybackProperty, new Binding(nameof(WorkstationPageVM.CanPlay)) { Source = vm, Mode = BindingMode.OneWay });
    }
    private void OnHeaderPlaybackSeek(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        e.Handled = true;
        pendingHeaderSeek = e.NewValue;
        if (!headerSeekRunning) headerSeekCompletion = ApplyHeaderSeeksAsync();
    }
    private async Task ApplyHeaderSeeksAsync()
    {
        headerSeekRunning = true;
        var page = headerPlaybackPage;
        try
        {
            while (ReferenceEquals(page, headerPlaybackPage) && pendingHeaderSeek is { } seconds && page?.DataContext is WorkstationPageVM vm)
            {
                pendingHeaderSeek = null;
                var position = TimeSpan.FromSeconds(seconds);
                if (vm.SeekCommand.IsRunning && vm.SeekCommand.ExecutionTask is { } current) await current;
                if (!ReferenceEquals(page, headerPlaybackPage)) break;
                try { if (vm.SeekCommand.CanExecute(position)) await vm.SeekCommand.ExecuteAsync(position); }
                finally { if (ReferenceEquals(page, headerPlaybackPage)) ShellHeader.CompletePlaybackSeek(seconds); }
            }
        }
        catch (Exception error) { System.Diagnostics.Trace.TraceError("Header seek failed: {0}", error); }
        finally { headerSeekRunning = false; if (pendingHeaderSeek is not null && headerPlaybackPage is not null) headerSeekCompletion = ApplyHeaderSeeksAsync(); }
    }
}
