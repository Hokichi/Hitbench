using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;

namespace Hitbench.Resources.CustomControls;

public sealed class BalloonCheckBoxAutomationPeer(BalloonCheckBox owner) : FrameworkElementAutomationPeer(owner), IToggleProvider
{
    protected override string GetClassNameCore() => nameof(BalloonCheckBox);

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.CheckBox;

    public override object? GetPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.Toggle ? this : base.GetPattern(patternInterface);

    public ToggleState ToggleState => owner.IsChecked ? ToggleState.On : ToggleState.Off;

    public void Toggle()
    {
        if (!IsEnabled()) throw new ElementNotEnabledException();
        owner.SetCurrentValue(BalloonCheckBox.IsCheckedProperty, !owner.IsChecked);
    }
}