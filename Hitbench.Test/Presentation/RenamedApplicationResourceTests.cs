using Hitbench.Core.Entities;
using System.Windows;

namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA), NonParallelizable]
public sealed class RenamedApplicationResourceTests
{
    [Test]
    public void ProductAssembliesExposeHitbenchNames()
    {
        Assert.That(typeof(App).Assembly.GetName().Name, Is.EqualTo("Hitbench"));
        Assert.That(typeof(AppSettings).Assembly.GetName().Name, Is.EqualTo("Hitbench.Core"));
        Assert.That(typeof(RenamedApplicationResourceTests).Assembly.GetName().Name, Is.EqualTo("Hitbench.Test"));
    }

    [TestCase("Resources/Themes/Dark.xaml")]
    [TestCase("Resources/Themes/Light.xaml")]
    [TestCase("Resources/Fonts/ReadexPro-Bold.ttf")]
    [TestCase("Resources/Fonts/ReadexPro-ExtraLight.ttf")]
    [TestCase("Resources/Fonts/ReadexPro-Light.ttf")]
    [TestCase("Resources/Fonts/ReadexPro-Medium.ttf")]
    [TestCase("Resources/Fonts/ReadexPro-SemiBold.ttf")]
    public void PackResourcesResolveFromHitbenchAssembly(string resourcePath)
    {
        _ = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        using var stream = Application.GetResourceStream(new Uri($"/Hitbench;component/{resourcePath}", UriKind.Relative))?.Stream;
        Assert.That(stream, Is.Not.Null);
        Assert.That(stream!.Length, Is.GreaterThan(0));
    }
}
