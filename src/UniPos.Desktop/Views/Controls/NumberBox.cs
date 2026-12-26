using System.Windows.Automation.Peers;
using System.Windows.Controls;
using UniPos.Desktop.Infrastructure;

namespace UniPos.Desktop.Views.Controls;

/// <summary>
/// A box beside number keys. On a touch till Windows opens its own keyboard for any box that says it holds text, and it
/// would cover the number keys: there this box only says that it has a value.
/// </summary>
public sealed class NumberBox : TextBox
{
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(NumberBox owner) : TextBoxAutomationPeer(owner)
    {
        public override object? GetPattern(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.Text && LocalPreferences.Current.TouchRegister ? null : base.GetPattern(patternInterface);
    }
}
