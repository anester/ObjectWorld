using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using ObjectWorld.Scripting.Language;

namespace ObjectWorld.Desktop.Views.Code;

/// <summary>
/// The completion list (spec 4 §3) for one <see cref="CodeEditor"/>: it opens on Roslyn's trigger
/// characters (<c>.</c>, the first letter of a word) and on Ctrl+Space. Requests run on the thread
/// pool; each keystroke cancels the previous one, and a result is dropped when the text has moved on.
/// The editor's document in the language service is opened here and closed when the editor leaves
/// the window.
/// </summary>
public sealed class CodeCompletion
{
    private readonly CodeEditor _editor;
    private readonly ScriptLanguageService _service;
    private readonly Type _globalsType;
    private ScriptDocument? _document;
    private CancellationTokenSource? _request;

    public CodeCompletion(CodeEditor editor, ScriptLanguageService service, Type globalsType)
    {
        _editor = editor;
        _service = service;
        _globalsType = globalsType;
        if (editor.IsAttachedToVisualTree())
            _document = service.Open(globalsType);
        editor.TextArea.TextEntered += (_, e) =>
        {
            if (e.Text is { Length: 1 } typed && Window is null)
                _ = ShowAsync(typed[0]);
        };
        editor.TextArea.TextEntering += (_, e) =>
        {
            // A character that can't continue the name accepts the selection, then is typed (as in Visual Studio).
            if (Window is { } window && e.Text is { Length: > 0 } text && !char.IsLetterOrDigit(text[0]) && text[0] != '_')
                window.CompletionList.RequestInsertion(e);
        };
        editor.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Space && e.KeyModifiers == KeyModifiers.Control)
            {
                e.Handled = true;
                _ = ShowAsync(null);
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        editor.AttachedToVisualTree += (_, _) => _document ??= _service.Open(_globalsType);
        editor.DetachedFromVisualTree += (_, _) => Close();
    }

    /// <summary>The open completion window, if any.</summary>
    public CompletionWindow? Window { get; private set; }

    /// <summary>The latest request, for tests: completes when its list is shown or dropped.</summary>
    public Task Pending { get; private set; } = Task.CompletedTask;

    /// <summary>Asks for a list at the caret: <paramref name="typed"/> is the character just typed, or null for Ctrl+Space.</summary>
    public Task ShowAsync(char? typed) => Pending = Request(typed);

    private async Task Request(char? typed)
    {
        if (_document is not { } document)
            return;
        _request?.Cancel();
        var cancel = _request = new CancellationTokenSource();
        var text = _editor.Text;
        var caret = _editor.CaretOffset;
        ScriptCompletionList list;
        try
        {
            list = await Task.Run(async () =>
            {
                if (typed is { } c && !_service.ShouldTrigger(document, text, caret, c))
                    return ScriptCompletionList.Empty;
                return await _service.GetCompletionsAsync(document, text, caret, typed, cancel.Token).ConfigureAwait(false);
            }, cancel.Token);
        }
        catch (Exception e) when (e is OperationCanceledException or InvalidOperationException)
        {
            return; // superseded, or the document was closed meanwhile
        }
        // Dropped when a newer request started or the text moved on while this one ran.
        if (cancel.IsCancellationRequested || _document != document || list.Items.IsEmpty || _editor.Text != text || _editor.CaretOffset != caret)
            return;
        Open(list, text, document);
    }

    private void Open(ScriptCompletionList list, string text, ScriptDocument document)
    {
        Window?.Close();
        var window = new CompletionWindow(_editor.TextArea)
        {
            StartOffset = list.SpanStart,
            EndOffset = list.SpanStart + list.SpanLength,
            CloseWhenCaretAtBeginning = true,
        };
        foreach (var item in list.Items)
            window.CompletionList.CompletionData.Add(new Entry(item, this, document, text));
        if (list.SpanLength > 0)
            window.CompletionList.SelectItem(text.Substring(list.SpanStart, list.SpanLength));
        window.Closed += (_, _) =>
        {
            if (Window == window)
                Window = null;
        };
        Window = window;
        window.Show();
    }

    private void Close()
    {
        _request?.Cancel();
        Window?.Close();
        if (_document is { } document)
            _service.Close(document);
        _document = null;
    }

    /// <summary>A short glyph per kind, standing in for an icon.</summary>
    public static string Glyph(CompletionKind kind) => kind switch
    {
        CompletionKind.Method => "M",
        CompletionKind.Property => "P",
        CompletionKind.Field => "F",
        CompletionKind.Event => "E",
        CompletionKind.Type => "T",
        CompletionKind.Namespace => "N",
        CompletionKind.Keyword => "K",
        CompletionKind.Local => "L",
        CompletionKind.Snippet => "S",
        _ => "·",
    };

    private sealed class Entry(ScriptCompletionItem item, CodeCompletion owner, ScriptDocument document, string text) : ICompletionData
    {
        private TextBlock? _description;

        public IImage? Image => null;
        public string Text => item.FilterText;
        public double Priority => 0;

        public object Content => new DockPanel
        {
            Children =
            {
                Docked(new TextBlock { Text = Glyph(item.Kind), Width = 16, Foreground = Brushes.Gray, FontWeight = FontWeight.SemiBold }, Dock.Left),
                Docked(new TextBlock { Text = item.Inline, Foreground = Brushes.Gray, Margin = new Thickness(12, 0, 0, 0) }, Dock.Right),
                new TextBlock { Text = item.DisplayText },
            },
        };

        /// <summary>Roslyn's description, filled in when first asked for.</summary>
        public object Description
        {
            get
            {
                if (_description is not null)
                    return _description;
                _description = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 420 };
                var target = _description;
                _ = Task.Run(() => owner._service.GetDescriptionAsync(document, text, item)).ContinueWith(
                    t => { if (t.IsCompletedSuccessfully) Dispatcher.UIThread.Post(() => target.Text = t.Result); },
                    TaskScheduler.Default);
                return _description;
            }
        }

        public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
        {
            var insert = item.Item.Properties.TryGetValue("InsertionText", out var insertion) ? insertion : item.DisplayText;
            textArea.Document.Replace(completionSegment, insert);
        }

        private static Control Docked(Control control, Dock dock)
        {
            DockPanel.SetDock(control, dock);
            return control;
        }
    }
}
