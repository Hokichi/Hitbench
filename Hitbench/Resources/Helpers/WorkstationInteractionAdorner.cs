using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Hitbench.Resources.Helpers;

internal sealed class WorkstationInteractionAdorner : Adorner
{
    private readonly Control indicator;

    internal WorkstationInteractionAdorner(FrameworkElement target, Style style) : base(target)
    {
        IsHitTestVisible = false;
        indicator = new Control { Style = style, Focusable = false };
        AddVisualChild(indicator);
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => index == 0
        ? indicator : throw new ArgumentOutOfRangeException(nameof(index));

    protected override Size MeasureOverride(Size constraint)
    {
        indicator.Measure(AdornedElement.RenderSize);
        return AdornedElement.RenderSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        indicator.Arrange(new Rect(finalSize));
        return finalSize;
    }
}
