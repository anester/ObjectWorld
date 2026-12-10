using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;

namespace ObjectWorld.Extensions.Browser;

/// <summary>
/// The address bar's text box. Through UI Automation, setting its value goes to that address, as
/// typing it and pressing Enter does (Spec 11 §6), so assistive tools and checks need no keystrokes.
/// </summary>
public sealed class AddressBox : TextBox
{
    protected override Type StyleKeyOverride => typeof(TextBox);

    /// <summary>What Enter does; the view sets it.</summary>
    public Func<string?, string?>? Submit { get; set; }

    protected override AutomationPeer OnCreateAutomationPeer() => new AddressBoxAutomationPeer(this);

    private sealed class AddressBoxAutomationPeer(AddressBox owner) : TextBoxAutomationPeer(owner), IValueProvider
    {
        void IValueProvider.SetValue(string? value)
        {
            owner.Text = value;
            owner.Submit?.Invoke(value);
        }
    }
}
