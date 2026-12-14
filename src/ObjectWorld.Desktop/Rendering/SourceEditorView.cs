using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.Views.Code;
using ObjectWorld.Extensibility.Avalonia;

namespace ObjectWorld.Desktop.Rendering;

/// <summary>
/// Source text with syntax highlighting (Spec 22 §4). Typing is stored, and Changed raised, when it
/// pauses and when focus leaves; Ctrl+Enter raises Submitted. A bound <c>text</c> is read-only.
/// </summary>
public sealed class SourceEditorView : ObjectView
{
    /// <summary>How long typing has to stop before it is stored.</summary>
    public static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(600);

    private readonly CodeEditor _editor = new(language: null);
    private readonly DispatcherTimer _timer;
    private readonly Border _frame;
    private ObjectSnapshot? _snapshot;
    private string _language = "";

    // The text as last read from or written to the object; the editor may be ahead of it while typing.
    private string _stored = "";
    private bool _applying;

    public SourceEditorView(IRenderContext context, ObjectId id) : base(context, id)
    {
        _timer = new DispatcherTimer { Interval = Pause };
        _timer.Tick += (_, _) => Commit();
        _editor.TextChanged += (_, _) =>
        {
            if (_applying || !Editable)
                return;
            _timer.Stop();
            _timer.Start();
        };
        _editor.TextArea.LostFocus += (_, _) => Commit();
        _editor.TextArea.SelectionChanged += (_, _) => StoreSelection();
        _editor.AddHandler(InputElement.KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        _frame = new Border { BorderBrush = Brushes.Silver, BorderThickness = new Avalonia.Thickness(1), Child = _editor };
        SetContent(_frame);
    }

    protected override Control InteractiveContent => _frame;

    public CodeEditor Editor => _editor;

    private bool Interactive => Context.Mode == CanvasMode.Interact && !IsDisposed;

    private bool Editable => Interactive && !_editor.IsReadOnly;

    protected override void Update(ObjectSnapshot snapshot)
    {
        _snapshot = snapshot;
        var language = snapshot.GetProperty("language").AsString();
        if (language != _language)
        {
            _language = language;
            _editor.SyntaxHighlighting = SourceHighlighting.For(language);
        }
        _editor.IsReadOnly = snapshot.GetProperty(PropertyKeys.ReadOnly).AsBool() || snapshot.Bindings.ContainsKey(PropertyKeys.Text);
        _editor.ShowLineNumbers = snapshot.GetProperty("lineNumbers").AsBool();
        _editor.WordWrap = snapshot.GetProperty("wordWrap").AsBool();

        var text = snapshot.GetProperty(PropertyKeys.Text).AsString();
        if (text != _stored)
        {
            // Changed by something else: it wins over typing not yet stored.
            _timer.Stop();
            _stored = text;
            if (_editor.Text != text)
            {
                _applying = true;
                try
                {
                    _editor.Text = text;
                }
                finally { _applying = false; }
            }
        }
        var name = snapshot.Name ?? "Source editor";
        AutomationProperties.SetName(_editor, name);
    }

    /// <summary>Stores what has been typed and raises Changed, if anything is waiting.</summary>
    public void Commit()
    {
        _timer.Stop();
        if (!Editable || _snapshot is null || _editor.Text == _stored)
            return;
        var text = _editor.Text;
        var previous = _stored;
        _stored = text;
        if (Context.Run(new SetPropertyCommand(Id, PropertyKeys.Text, WorldValue.Of(text))).Succeeded)
            Context.RaiseObjectEvent(Id, SlotNames.Changed, WorldValue.Of(text));
        else
            _stored = previous;
    }

    private void StoreSelection()
    {
        if (_applying || !Interactive || _snapshot is not { } s)
            return;
        var selected = _editor.SelectedText;
        if (selected.Length <= BuiltInTypes.MaxSourceLength && s.GetProperty("selectedText").AsString() != selected)
            Context.Run(new SetPropertyCommand(Id, "selectedText", WorldValue.Of(selected)));
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || !e.KeyModifiers.HasFlag(KeyModifiers.Control) || !Interactive)
            return;
        Commit();
        StoreSelection();
        Context.RaiseObjectEvent(Id, SlotNames.Submitted, WorldValue.Of(_editor.Text));
        e.Handled = true;
    }

    public override void Dispose()
    {
        _timer.Stop();
        base.Dispose();
    }
}
