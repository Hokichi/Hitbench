using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;

namespace Hitbench.Resources.CustomControls;

public sealed class BalloonRadioButtonAutomationPeer(BalloonRadioButton owner)
    : FrameworkElementAutomationPeer(owner), ISelectionItemProvider
{
    protected override string GetClassNameCore() => nameof(BalloonRadioButton);

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.RadioButton;

    public override object? GetPattern(PatternInterface patternInterface) =>
        patternInterface == PatternInterface.SelectionItem ? this : base.GetPattern(patternInterface);

    public bool IsSelected => owner.IsChecked;
    public IRawElementProviderSimple? SelectionContainer => null;

    public void Select()
    {
        if (!IsEnabled()) throw new ElementNotEnabledException();
        owner.SetCurrentValue(BalloonCheckBox.IsCheckedProperty, true);
    }

    public void AddToSelection() => Select();

    public void RemoveFromSelection()
    {
        if (!IsEnabled()) throw new ElementNotEnabledException();
        if (owner.IsChecked) throw new InvalidOperationException("A radio group requires one selected choice.");
    }
}