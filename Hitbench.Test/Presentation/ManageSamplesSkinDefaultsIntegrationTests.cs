using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.Messaging;
using Hitbench.Resources.Helpers;
using Hitbench.ViewModels.Popups;
using Hitbench.Views.Popups;

namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA)]
[NonParallelizable]
public class ManageSamplesSkinDefaultsIntegrationTests
{
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Descendants(System.Windows.Media.VisualTreeHelper.GetChild(root, i)))
                yield return child;
    }

    [Test]
    public void DrawerUsesExpandersAndCanonicalCheckboxWithoutTabStops()
    {
        new SharedUiResourceIntegrationTests().SharedResources_LoadTogetherAndProvideReusableControlContracts();
        var files = new StubSampleFileService(["a.wav"]);
        var vm = new ManageSamplesPopupVM(new("project.json", null, Guid.NewGuid()), files, new(files), new StubSampleFileDialogService([]), new StubSampleRemovalDialogService(), new WeakReferenceMessenger(), new ImmediateUiScheduler(), new StubSamplePreviewService());
        try
        {
            var drawer = new ManageSamplesDrawer(vm); KeyboardNavigationPolicy.SetSuppressTabNavigation(drawer, true);
            vm.AllowDefaults = true;
            vm.SkinDefaultEntries.Add(new("skin.wav"));
            UiTestPump.Layout(drawer, 400, 600);
            var skin = drawer.FindName("SkinDefaultsExpander") as Expander;
            var project = drawer.FindName("ProjectSamplesExpander") as Expander;
            Assert.That(skin, Is.Not.Null); Assert.That(project, Is.Not.Null);
            UiControlContract.AssertStyle<Expander>(skin!, "OHsManageSamplesSkinExpanderStyle");
            Assert.That(skin!.Style.BasedOn, Is.SameAs(skin.FindResource(typeof(Expander))));
            var checkbox = (CheckBox)drawer.FindName("AllowDefaultsCheckBox");
            UiControlContract.AssertStyle<CheckBox>(checkbox, "RegularCheckBoxStyle");
            Assert.That(checkbox.IsTabStop, Is.False);
            var skinItems = (ItemsControl)drawer.FindName("SkinDefaultRows");
            var menu = Descendants(skinItems).OfType<Hitbench.Resources.CustomControls.BalloonMenu>().Single();
            Assert.That(menu.IsEnabled, Is.False);
            Assert.That(menu.Options, Is.Empty);
            Assert.That(Descendants(skinItems).OfType<Hitbench.Resources.CustomControls.BalloonButton>()
                .Any(button => button.Command == vm.PlayCommand && button.IsEnabled), Is.True);
            Assert.That(skin!.IsExpanded, Is.True); skin.IsExpanded = false;
            Assert.That(project!.IsExpanded, Is.True);
        }
        finally { UiTestPump.Run(vm.DeactivateAsync()); }
    }
}
