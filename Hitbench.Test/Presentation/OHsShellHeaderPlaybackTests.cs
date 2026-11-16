using Hitbench.Views.Shell;
namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA), NonParallelizable]
public class OHsShellHeaderPlaybackTests
{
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
