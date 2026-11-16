using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Hitbench.Views.Shell;

public partial class OHsShellHeader
{
    public static readonly DependencyProperty PlaybackPositionSecondsProperty = DependencyProperty.Register(nameof(PlaybackPositionSeconds), typeof(double), typeof(OHsShellHeader), new PropertyMetadata(0d, OnPlaybackChanged));
    public static readonly DependencyProperty PlaybackDurationSecondsProperty = DependencyProperty.Register(nameof(PlaybackDurationSeconds), typeof(double), typeof(OHsShellHeader), new PropertyMetadata(0d, OnPlaybackChanged));
    public static readonly DependencyProperty CanSeekPlaybackProperty = DependencyProperty.Register(nameof(CanSeekPlayback), typeof(bool), typeof(OHsShellHeader), new PropertyMetadata(false, OnPlaybackChanged));
    public double PlaybackPositionSeconds { get => (double)GetValue(PlaybackPositionSecondsProperty); set => SetValue(PlaybackPositionSecondsProperty, value); }
    public double PlaybackDurationSeconds { get => (double)GetValue(PlaybackDurationSecondsProperty); set => SetValue(PlaybackDurationSecondsProperty, value); }
    public bool CanSeekPlayback { get => (bool)GetValue(CanSeekPlaybackProperty); set => SetValue(CanSeekPlaybackProperty, value); }
    public static readonly RoutedEvent PlaybackSeekRequestedEvent = EventManager.RegisterRoutedEvent(nameof(PlaybackSeekRequested), RoutingStrategy.Bubble, typeof(RoutedPropertyChangedEventHandler<double>), typeof(OHsShellHeader));
    public event RoutedPropertyChangedEventHandler<double> PlaybackSeekRequested { add => AddHandler(PlaybackSeekRequestedEvent, value); remove => RemoveHandler(PlaybackSeekRequestedEvent, value); }
    private bool playbackScrubbing, updatingPlayback;
    private static void OnPlaybackChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((OHsShellHeader)d).RefreshPlaybackSlider();
    private void RefreshPlaybackSlider()
    {
        if (PlaybackSlider is null) return;
        if (!CanSeekPlayback) playbackScrubbing = false;
        if (playbackScrubbing) return;
        updatingPlayback = true;
        try
        {
            PlaybackSlider.Maximum = double.IsFinite(PlaybackDurationSeconds) ? Math.Max(0, PlaybackDurationSeconds) : 0;
            PlaybackSlider.Value = double.IsFinite(PlaybackPositionSeconds) ? Math.Clamp(PlaybackPositionSeconds, 0, PlaybackSlider.Maximum) : 0;
        }
        finally { updatingPlayback = false; }
    }
    internal void BeginPlaybackScrub() => playbackScrubbing = CanSeekPlayback;
    internal void EndPlaybackScrub() { playbackScrubbing = false; RefreshPlaybackSlider(); }
    internal bool RequestPlaybackSeek(double seconds)
    {
        if (!IsWorkstationVisible || !CanSeekPlayback || !double.IsFinite(seconds) || !double.IsFinite(PlaybackDurationSeconds) || PlaybackDurationSeconds <= 0) return false;
        RaiseEvent(new RoutedPropertyChangedEventArgs<double>(PlaybackPositionSeconds, Math.Clamp(seconds, 0, PlaybackDurationSeconds), PlaybackSeekRequestedEvent));
        return true;
    }
    private void OnPlaybackSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!updatingPlayback && PlaybackSlider is not null && (playbackScrubbing || PlaybackSlider.IsKeyboardFocusWithin || PlaybackSlider.IsMouseCaptureWithin)) RequestPlaybackSeek(e.NewValue);
    }
    private void OnPlaybackMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e) => BeginPlaybackScrub();
    private void OnPlaybackMouseUp(object sender, System.Windows.Input.MouseButtonEventArgs e) => EndPlaybackScrub();
    private void OnPlaybackDragStarted(object sender, DragStartedEventArgs e) => BeginPlaybackScrub();
    private void OnPlaybackDragCompleted(object sender, DragCompletedEventArgs e) => EndPlaybackScrub();
}
