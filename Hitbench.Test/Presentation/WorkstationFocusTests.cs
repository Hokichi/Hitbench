using System.Windows.Controls;
using System.Windows;
using System.Windows.Input;
using Hitbench.Resources.Helpers;

namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA)]
public class WorkstationFocusTests
{
    [Test]
    public void OwnershipFollowsTheNearestRegisteredRoot()
    {
        var page = new Grid();
        var firstDrawer = new Grid();
        var secondDrawer = new Grid();
        var firstButton = new Button();
        var secondButton = new Button();
        page.Children.Add(firstDrawer);
        page.Children.Add(secondDrawer);
        firstDrawer.Children.Add(firstButton);
        secondDrawer.Children.Add(secondButton);
        using var pagePolicy = new WorkstationFocusPolicy(page);
        using var firstPolicy = new WorkstationFocusPolicy(firstDrawer);
        using var secondPolicy = new WorkstationFocusPolicy(secondDrawer);

        Assert.That(WorkstationFocusPolicy.FindOwner(firstButton), Is.SameAs(firstDrawer));
        Assert.That(WorkstationFocusPolicy.FindOwner(secondButton), Is.SameAs(secondDrawer));
        Assert.That(WorkstationFocusPolicy.FindOwner(new Button()), Is.Null);
        firstDrawer.Children.Remove(firstButton);
        page.Children.Add(firstButton);
        Assert.That(WorkstationFocusPolicy.FindOwner(firstButton), Is.SameAs(page));
    }

    [Test]
    public void LogicalFocusAssignedToChildReturnsToItsRoot()
    {
        var root = new Grid { Focusable = true };
        var child = new Button();
        root.Children.Add(child);
        using var policy = new WorkstationFocusPolicy(root);

        FocusManager.SetFocusedElement(root, child);

        Assert.That(FocusManager.GetFocusedElement(root), Is.SameAs(root));
        Assert.That(child.IsFocused, Is.False);
    }

    [Test]
    public void OuterScopeCannotKeepADrawerChildAsItsRestorationTarget()
    {
        var page = new Grid();
        var drawer = new Grid { Focusable = true };
        var child = new Button();
        page.Children.Add(drawer);
        drawer.Children.Add(child);
        using var pagePolicy = new WorkstationFocusPolicy(page);
        using var drawerPolicy = new WorkstationFocusPolicy(drawer);

        FocusManager.SetFocusedElement(page, child);

        Assert.That(FocusManager.GetFocusedElement(page), Is.Null);
        Assert.That(FocusManager.GetFocusedElement(drawer), Is.SameAs(drawer));
        Assert.That(child.IsFocused, Is.False);
    }

    [Test]
    public void HandledPreviewFocusAttemptStillRoutesToTheDrawer()
    {
        var page = new Grid();
        var drawer = new Grid { Focusable = true };
        var child = new Button();
        drawer.Children.Add(child);
        page.Children.Add(drawer);
        using var pagePolicy = new WorkstationFocusPolicy(page);
        using var drawerPolicy = new WorkstationFocusPolicy(drawer);
        var attempt = new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, null, child)
        {
            RoutedEvent = Keyboard.PreviewGotKeyboardFocusEvent,
            Handled = true
        };

        child.RaiseEvent(attempt);

        Assert.That(FocusManager.GetFocusedElement(drawer), Is.SameAs(drawer));
        Assert.That(FocusManager.GetFocusedElement(page), Is.Null);
    }
}
