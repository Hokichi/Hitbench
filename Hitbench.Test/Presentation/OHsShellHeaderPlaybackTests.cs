using Hitbench.Views.Shell;
namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA), NonParallelizable]
public class OHsShellHeaderPlaybackTests
{
    [Test]
    public void MouseDownBeforeCaptureAllowsClickSeekDuringPositionUpdates()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var header = new OHsShellHeader { IsWorkstationVisible = true, CanSeekPlayback = true, PlaybackDurationSeconds = 10, PlaybackPositionSeconds = 2 };
        var slider = (Hitbench.Resources.CustomControls.ValueSlider)header.FindName("PlaybackSlider");
        var requested = new List<double>(); header.PlaybackSeekRequested += (_, e) => requested.Add(e.NewValue);
        slider.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = System.Windows.UIElement.PreviewMouseLeftButtonDownEvent });
        slider.Value = 7;
        header.PlaybackPositionSeconds = 3;
        Assert.That(requested, Is.EqualTo(new[] { 7d }));
        Assert.That(slider.Value, Is.EqualTo(7));
        header.EndPlaybackScrub();
    }
    [Test]
    public void PlaybackUpdatesDoNotSeekAndDragKeepsUserPosition()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var header = new OHsShellHeader { IsWorkstationVisible = true, CanSeekPlayback = true, PlaybackDurationSeconds = 10 };
        var slider = (Hitbench.Resources.CustomControls.ValueSlider)header.FindName("PlaybackSlider");
        UiControlContract.AssertStyle<Hitbench.Resources.CustomControls.ValueSlider>(slider, "OHsShellPlaybackSliderStyle");
        Hitbench.Resources.Helpers.KeyboardNavigationPolicy.SetSuppressTabNavigation(header, true);
        Assert.That(slider.IsTabStop, Is.False);
        var requests = new List<double>();
        header.PlaybackSeekRequested += (_, e) => requests.Add(e.NewValue);
        header.PlaybackPositionSeconds = 2;
        Assert.That(requests, Is.Empty);
        header.BeginPlaybackScrub();
        Assert.That(header.RequestPlaybackSeek(7), Is.True);
        header.PlaybackPositionSeconds = 3;
        Assert.That(requests, Is.EqualTo(new[] { 7d }));
        header.EndPlaybackScrub();
        header.CanSeekPlayback = false;
        Assert.That(header.RequestPlaybackSeek(8), Is.False);
        Assert.That(header.RequestPlaybackSeek(double.NaN), Is.False);
    }
}
