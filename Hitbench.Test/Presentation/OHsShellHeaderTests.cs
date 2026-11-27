using System.Windows;
using System.Windows.Automation;
using Hitbench.Views.Shell;
using Hitbench.Resources.CustomControls;

namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA), NonParallelizable]
public sealed class OHsShellHeaderTests
{
    [Test]
    public void LongRtlProjectIdentityPreservesDataAndHeaderRequests()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var title = string.Concat(Enumerable.Repeat("Project 日本語 العربية ไทย ", 12));
        var header = new OHsShellHeader { ProjectName = title, FlowDirection = FlowDirection.RightToLeft, CanGoBack = true, IsWorkstationVisible = true };
        UiTestPump.Layout(header, 640, 100);
        var data = header.FindResource("OHsShellProjectNameStyle");
        var text = FindText(header).Single(block => ReferenceEquals(block.Style, data));
        Assert.That(text.Text, Is.EqualTo(title));
        Assert.That(text.ToolTip, Is.EqualTo(title));
        var requests = 0;
        header.GoBackRequested += (_, _) => requests++;
        ((BalloonButton)header.FindName("GoBackButton")).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.That(requests, Is.EqualTo(1));
    }

    private static IEnumerable<System.Windows.Controls.TextBlock> FindText(DependencyObject root)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is System.Windows.Controls.TextBlock text) yield return text;
            foreach (var descendant in FindText(child)) yield return descendant;
        }
    }

    [Test]
    public void DownloadAvailabilityAndRequestUseIndependentHeaderContract()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var header = new OHsShellHeader();
        var group = (FrameworkElement)header.FindName("UpdateActions");
        var button = (BalloonButton)header.FindName("DownloadUpdateButton");
        Assert.That(group.Visibility, Is.EqualTo(Visibility.Collapsed));
        header.IsUpdateAvailable = true;
        header.CanDownloadUpdate = true;
        Assert.That(group.Visibility, Is.EqualTo(Visibility.Visible));
        Assert.That(button.ShouldShowText, Is.False);
        Assert.That(AutomationProperties.GetName(button), Is.EqualTo("Download update"));
        Hitbench.Resources.Helpers.KeyboardNavigationPolicy.SetSuppressTabNavigation(header, true);
        Assert.That(button.IsTabStop, Is.False);
        Assert.That(button.ButtonIcon, Is.SameAs(header.FindResource("Download")));
        UiControlContract.AssertStyle<BalloonButton>(button, "OHsShellHeaderUpdateActionStyle");
        var requests = 0;
        header.DownloadUpdateRequested += (_, _) => requests++;
        button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.That(requests, Is.EqualTo(1));
        header.IsWorkstationVisible = true;
        header.IsWorkstationVisible = false;
        Assert.That(group.Visibility, Is.EqualTo(Visibility.Visible));
        header.IsUpdateAvailable = false;
        Assert.That(group.Visibility, Is.EqualTo(Visibility.Collapsed));
    }

    [TestCase("GoBackButton", 0)]
    [TestCase("MinimizeButton", 1)]
    [TestCase("MaximizeRestoreButton", 2)]
    [TestCase("CloseButton", 3)]
    public void ActionsRaiseOnlyTheirOwnRequest(string name, int expected)
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var header = new OHsShellHeader { CanGoBack = true, IsWorkstationVisible = true };
        var requests = new List<int>();
        header.GoBackRequested += (_, _) => requests.Add(0);
        header.MinimizeRequested += (_, _) => requests.Add(1);
        header.MaximizeRestoreRequested += (_, _) => requests.Add(2);
        header.CloseRequested += (_, _) => requests.Add(3);
        var action = (BalloonButton)header.FindName(name);
        action.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.That(requests, Is.EqualTo(new[] { expected }));
    }

    [Test]
    public void ReturnAvailabilityFollowsPublicContract()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var header = new OHsShellHeader { CanGoBack = false, IsWorkstationVisible = true };
        UiTestPump.Layout(header, 900, 100);
        var action = (BalloonButton)header.FindName("GoBackButton");
        Assert.That(action.IsEnabled, Is.False);
        header.CanGoBack = true;
        Assert.That(action.IsEnabled, Is.True);
    }

    [Test]
    public void HomeChromeRetainsVisibilityAndReturnContract()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var header = new OHsShellHeader { CanGoBack = true, IsWorkstationVisible = true };
        UiTestPump.Layout(header, 900, 100);
        var home = (BalloonButton)header.FindName("GoBackButton");
        var actions = (FrameworkElement)header.FindName("WorkstationActions");
        Assert.That(AutomationProperties.GetName(home), Is.EqualTo("Return to projects"));
        Assert.That(home.ButtonIcon, Is.SameAs(home.FindResource("Home")));
        Assert.That(home.FocusVisualStyle, Is.SameAs(home.FindResource("OHsSampleManagerKeyboardFocusStyle")));
        UiControlContract.AssertStyle<BalloonButton>(home, "OHsMainWindowGoBackStyle");
        header.CanGoBack = false;
        Assert.That(home.IsEnabled, Is.False);
        Assert.That(actions.Visibility, Is.EqualTo(Visibility.Visible));
        header.IsWorkstationVisible = false;
        Assert.That(actions.Visibility, Is.EqualTo(Visibility.Collapsed));
    }

    [Test]
    public void ProjectIdentityReplacesBrandAndFollowsLiveTitle()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var header = new OHsShellHeader();
        var brand = (FrameworkElement)header.FindName("HitbenchBrand");
        var actions = (FrameworkElement)header.FindName("WorkstationActions");
        Assert.That(brand.Visibility, Is.EqualTo(Visibility.Visible));
        Assert.That(actions.Visibility, Is.EqualTo(Visibility.Collapsed));

        header.IsWorkstationVisible = true;
        Assert.That(brand.Visibility, Is.EqualTo(Visibility.Collapsed));
        Assert.That(actions.Visibility, Is.EqualTo(Visibility.Visible));
        header.ProjectName = "First project";
        UiTestPump.Layout(header, 640, 100);
        var title = (System.Windows.Controls.TextBlock)header.FindName("ProjectTitle");
        Assert.That(title.Text, Is.EqualTo("First project"));
        header.ProjectName = "Updated project";
        Assert.That(title.Text, Is.EqualTo("Updated project"));
        Assert.That(title.ToolTip, Is.EqualTo("Updated project"));

        header.IsWorkstationVisible = false;
        Assert.That(brand.Visibility, Is.EqualTo(Visibility.Visible));
        Assert.That(actions.Visibility, Is.EqualTo(Visibility.Collapsed));
    }

    [Test]
    public void MaximizeStateUpdatesAccessibleAction()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var header = new OHsShellHeader { IsMaximized = true };
        var action = (BalloonButton)header.FindName("MaximizeRestoreButton");
        Assert.That(AutomationProperties.GetName(action), Is.EqualTo("Restore"));
        header.IsMaximized = false;
        Assert.That(action.ButtonText, Is.EqualTo("Maximize"));
        UiControlContract.AssertStyle<BalloonButton>(action, "OHsBalloonNeutralActionStyle");
    }
}

