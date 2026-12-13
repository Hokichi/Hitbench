using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Hitbench.Resources.CustomControls;
using Hitbench.Resources.Helpers;

namespace Hitbench.Test.Presentation;

[Apartment(ApartmentState.STA)]
[NonParallelizable]
public sealed class SegmentedToggleFocusTests
{
    [Test]
    public void PointerDownPreservesPreviousTargetOnlyForSegments()
    {
        var previous = new Button();
        var other = new Button();
        var labelFactory = new FrameworkElementFactory(typeof(TextBlock), "TestLabel");
        labelFactory.SetValue(TextBlock.TextProperty, "Option");
        var option = new SegmentedToggleOption
        {
            Template = new ControlTemplate(typeof(SegmentedToggleOption))
            {
                VisualTree = labelFactory
            }
        };
        var root = new StackPanel { Focusable = true, Children = { previous, option, other } };
        using var source = new InMemoryPresentationSource { RootVisual = root };
        root.Measure(new Size(100, 100));
        root.Arrange(new Rect(0, 0, 100, 100));
        option.ApplyTemplate();
        var label = (TextBlock)option.Template.FindName("TestLabel", option);
        using var policy = new WorkstationFocusPolicy(root);
        policy.SetTarget(previous);

        Assert.That(option.IsVisible, Is.True);
        Assert.That(WorkstationFocusPolicy.FindOwner(label), Is.SameAs(root));
        Assert.That(policy.InteractionTarget, Is.SameAs(previous));
        Press(option);
        Assert.That(policy.InteractionTarget, Is.SameAs(previous));
        Press(label);
        Assert.That(policy.InteractionTarget, Is.SameAs(previous));
        Press(other);
        Assert.That(policy.InteractionTarget, Is.SameAs(other));

        static void Press(UIElement element) =>
            element.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            {
                RoutedEvent = Mouse.PreviewMouseDownEvent
            });
    }
}
