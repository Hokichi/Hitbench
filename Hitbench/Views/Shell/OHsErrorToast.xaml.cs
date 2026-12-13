using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Hitbench.Resources.Messages;

namespace Hitbench.Views.Shell;

public partial class OHsErrorToast : UserControl
{
    private readonly bool hasDetail;
    internal TranslateTransform Motion { get; } = new();
    internal bool IsDetailOpen => DetailSurface.Visibility == Visibility.Visible;
    internal event Action<bool>? PointerOverChanged;

    internal OHsErrorToast(OHsWorkstationErrorMessage message)
    {
        InitializeComponent();
        RenderTransform = Motion;
        hasDetail = !string.IsNullOrWhiteSpace(message.Detail);
        SummaryText.Text = message.Summary;
        DetailText.Text = message.Detail ?? string.Empty;
        AutomationProperties.SetName(this, hasDetail ? $"{message.Summary}\n{message.Detail}" : message.Summary);
    }

    internal void SetPointerOver(bool over)
    {
        Panel.SetZIndex(this, over ? 1 : 0);
        DetailSurface.Visibility = over && hasDetail ? Visibility.Visible : Visibility.Collapsed;
        PointerOverChanged?.Invoke(over);
    }

    internal void SetDetailHeight(double height) => DetailSurface.MaxHeight = Math.Max(0, height);

    internal bool ContainsDetail(DependencyObject? origin)
    {
        var visual = origin is FrameworkContentElement content ? content.Parent : origin;
        return IsDetailOpen && visual is Visual &&
            (visual == DetailSurface || DetailSurface.IsAncestorOf(visual));
    }

    internal void Announce() =>
        UIElementAutomationPeer.CreatePeerForElement(this)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        SetPointerOver(true);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        SetPointerOver(false);
    }
}
