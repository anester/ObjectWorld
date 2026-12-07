using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.Highlighting;

namespace ObjectWorld.Desktop.Views.Code;

/// <summary>
/// The code box (spec 4 §1): AvaloniaEdit with syntax highlighting, line numbers, the monospace font
/// and Tab = 4 spaces. Window shortcuts treat it like a text box, and F1 in it opens help on the symbol at the caret.
/// </summary>
public sealed class CodeEditor : TextEditor
{
    public static readonly FontFamily Monospace = new("Cascadia Mono, Consolas, monospace");

    protected override Type StyleKeyOverride => typeof(TextEditor);

    /// <param name="language">An AvaloniaEdit highlighting name, e.g. <c>C#</c> or <c>TSQL</c>; null for none.</param>
    public CodeEditor(string? language = "C#", string? automationName = null)
    {
        Classes.Add(HelpView.CodeEditorClass);
        FontFamily = Monospace;
        FontSize = 12;
        ShowLineNumbers = true;
        WordWrap = false;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Options.ConvertTabsToSpaces = true;
        Options.IndentationSize = 4;
        Options.EnableHyperlinks = false;
        Options.EnableEmailHyperlinks = false;
        if (language is not null)
            SyntaxHighlighting = HighlightingManager.Instance.GetDefinition(language);
        TextArea.TextView.BackgroundRenderers.Add(Brackets);
        TextArea.Caret.PositionChanged += (_, _) => UpdateBrackets();
        TextChanged += (_, _) => UpdateBrackets();
        if (automationName is not null)
            AutomationProperties.SetName(this, automationName);
    }

    protected override Avalonia.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new CodeEditorAutomationPeer(this);

    /// <summary>The language features attached to this editor, if any (C# editors only).</summary>
    public CodeCompletion? Completion { get; internal set; }

    /// <summary>The code editor <paramref name="source"/> is, or is inside; null for none.</summary>
    public static CodeEditor? From(object? source) =>
        source as CodeEditor ?? (source as Visual)?.FindAncestorOfType<CodeEditor>();

    /// <summary>Draws the bracket pair next to the caret.</summary>
    public BracketHighlighter Brackets { get; } = new();

    private void UpdateBrackets()
    {
        var match = BracketHighlighter.FindMatch(Text, CaretOffset);
        if (match == Brackets.Match)
            return;
        Brackets.Match = match;
        TextArea.TextView.InvalidateLayer(Brackets.Layer);
    }

    /// <summary>True when <paramref name="source"/> (e.g. a key event's source) is a code editor or inside one.</summary>
    public static bool Contains(object? source) =>
        source is Visual visual && (visual is CodeEditor || visual.FindAncestorOfType<CodeEditor>() is not null);

    /// <summary>True for text boxes and code editors, where Ctrl+C, Ctrl+Z and Delete belong to the text.</summary>
    public static bool IsTextInput(object? source) => source is TextBox || Contains(source);
}
