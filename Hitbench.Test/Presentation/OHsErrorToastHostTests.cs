using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Hitbench.Views.Shell;

namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA), NonParallelizable]
public sealed class OHsErrorToastHostTests
{
    [SetUp]
    public void LoadResources()
    {
        var app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        UiTestPump.EnsureFontResources(app);
        foreach (var path in new[] { "Themes/Dark", "Themes/Tokens", "Icons", "Styles/Grid", "Styles/ItemsControl",
                     "Styles/Border", "Styles/Control", "Styles/TextBlock", "Styles/ScrollViewer" })
        {
            var source = new Uri($"/Hitbench;component/Resources/{path}.xaml", UriKind.Relative);
            if (app.Resources.MergedDictionaries.All(dictionary => dictionary.Source != source))
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = source });
        }
    }

    [Test]
    public void OptionalDetailFollowsHover()
    {
        var toast = new OHsErrorToast(new("Import failed", "Unreadable file"));
        Assert.That(toast.IsDetailOpen, Is.False);
        toast.SetPointerOver(true);
        Assert.That(toast.IsDetailOpen, Is.True);
        var detail = (ScrollViewer)toast.FindName("DetailViewer");
        Assert.That(toast.ContainsDetail(detail), Is.True);
        toast.SetPointerOver(false);
        Assert.That(toast.IsDetailOpen, Is.False);
        Assert.That(toast.ContainsDetail(detail), Is.False);

        var summaryOnly = new OHsErrorToast(new("Import failed", "  "));
        summaryOnly.SetPointerOver(true);
        Assert.That(summaryOnly.IsDetailOpen, Is.False);
    }

    [Test]
    public void ToastAndDescendantsAreNeverFocusTargets()
    {
        var host = new OHsErrorToastHost();
        try
        {
            host.Enqueue(new("Import failed", "Unreadable file"));
            UiTestPump.Layout(host, 420, 320);
            var toast = Descendants(host).OfType<OHsErrorToast>().Single();
            toast.SetPointerOver(true);
            UiTestPump.Layout(host, 420, 320);
            Assert.That(Descendants(host).OfType<UIElement>().Where(element => element.Focusable), Is.Empty);
            Assert.That(Descendants(host).OfType<Control>().Where(control => control.IsTabStop), Is.Empty);
        }
        finally { host.Clear(); }
    }

    [Test]
    public void ToastUsesSharedSurfaceAndAccessibleMessage()
    {
        var host = new OHsErrorToastHost();
        var list = (FrameworkElement)host.FindName("ToastStack");
        UiControlContract.AssertStyle<ItemsControl>(list, "BaseItemsControlStyle");
        Assert.That(((ItemsControl)list).ItemsPanel, Is.SameAs(list.FindResource("VerticalStackItemsPanelTemplate")));
        var toast = new OHsErrorToast(new("Import failed", "Unreadable file"));
        var summary = (Border)toast.FindName("SummarySurface");
        UiControlContract.AssertStyle<Border>(summary, "OHsErrorToastSurfaceStyle");
        Assert.That(summary.Style.BasedOn, Is.SameAs(toast.FindResource("OHsPopupSurfaceBorderStyle")));
        Assert.That(AutomationProperties.GetLiveSetting(toast), Is.EqualTo(AutomationLiveSetting.Polite));
        Assert.That(AutomationProperties.GetName(toast), Does.Contain("Import failed").And.Contain("Unreadable file"));
    }

    [Test]
    public void LongRightToLeftDetailScrollsWithoutMovingSummary()
    {
        var host = new OHsErrorToastHost { TextFlowDirection = FlowDirection.RightToLeft };
        try
        {
            host.Enqueue(new("تعذر الاستيراد", string.Concat(Enumerable.Repeat("تعذرت قراءة هذا الملف. ", 90))));
            UiTestPump.Layout(host, 300, 240);
            var toast = Descendants(host).OfType<OHsErrorToast>().Single();
            var summary = (Border)toast.FindName("SummarySurface");
            var originalPosition = summary.TranslatePoint(new Point(), host);
            var originalBounds = summary.RenderSize;
            toast.SetPointerOver(true);
            UiTestPump.Layout(host, 300, 240);
            Assert.That(summary.FlowDirection, Is.EqualTo(FlowDirection.RightToLeft));
            Assert.That(summary.TranslatePoint(new Point(), host), Is.EqualTo(originalPosition));
            Assert.That(summary.RenderSize, Is.EqualTo(originalBounds));
            var detail = (ScrollViewer)toast.FindName("DetailViewer");
            Assert.That(host.ContainsDetail(detail), Is.True);
            Assert.That(detail.ScrollableHeight, Is.Positive);
            var detailPoint = detail.TranslatePoint(new Point(detail.ActualWidth / 2, detail.ActualHeight / 2), host);
            Assert.That(host.ContainsDetail(VisualTreeHelper.HitTest(host, detailPoint)?.VisualHit), Is.True);
            detail.LineDown();
            UiTestPump.Layout(host, 300, 240);
            Assert.That(detail.VerticalOffset, Is.Positive);
        }
        finally { host.Clear(); }
    }

    [TestCase(FlowDirection.LeftToRight)]
    [TestCase(FlowDirection.RightToLeft)]
    public void ToastUsesPhysicalRightCornerInBothShellDirections(FlowDirection direction)
    {
        var physicalRoot = new Grid { FlowDirection = FlowDirection.LeftToRight };
        var shell = new Grid { FlowDirection = direction };
        var host = new OHsErrorToastHost { TextFlowDirection = direction };
        physicalRoot.Children.Add(shell);
        shell.Children.Add(host);
        try
        {
            host.Enqueue(new("Import failed"));
            const double width = 480;
            const double height = 320;
            UiTestPump.Layout(physicalRoot, width, height);
            var toast = Descendants(host).OfType<OHsErrorToast>().Single();
            var center = toast.TranslatePoint(new Point(toast.ActualWidth / 2, toast.ActualHeight / 2), physicalRoot);
            Assert.That(center.X, Is.GreaterThan(width / 2));
            Assert.That(center.Y, Is.GreaterThan(height / 2));
        }
        finally { host.Clear(); }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        yield return parent;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
            foreach (var child in Descendants(VisualTreeHelper.GetChild(parent, index)))
                yield return child;
    }
}
