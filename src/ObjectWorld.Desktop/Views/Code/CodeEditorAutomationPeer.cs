using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;

namespace ObjectWorld.Desktop.Views.Code;

/// <summary>
/// UI Automation for <see cref="CodeEditor"/> (AvaloniaEdit has no peer of its own): an Edit control
/// whose ValuePattern reads and sets the text (setting puts the caret at the end), and whose
/// ExpandCollapsePattern opens the completion list at the caret, as Ctrl+Space does, and closes it.
/// Screen readers get the text; UIA checks (spec 4 §8) can drive completion without keystrokes.
/// </summary>
public sealed class CodeEditorAutomationPeer(CodeEditor owner) : ControlAutomationPeer(owner), IValueProvider, IExpandCollapseProvider
{
    private new CodeEditor Owner => (CodeEditor)base.Owner;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Edit;

    protected override string GetClassNameCore() => nameof(CodeEditor);

    protected override bool IsKeyboardFocusableCore() => true;

    public bool IsReadOnly => Owner.IsReadOnly;

    public string? Value => Owner.Text;

    public void SetValue(string? value)
    {
        if (Owner.IsReadOnly)
            throw new InvalidOperationException("The editor is read-only.");
        Owner.Text = value ?? "";
        Owner.CaretOffset = Owner.Text.Length;
    }

    public ExpandCollapseState ExpandCollapseState =>
        Owner.Completion?.Window is not null ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;

    public bool ShowsMenu => false;

    public void Expand()
    {
        if (Owner.Completion is not { } completion)
            throw new InvalidOperationException("This editor has no completion.");
        _ = completion.ShowAsync(null);
    }

    public void Collapse() => Owner.Completion?.Window?.Close();
}
