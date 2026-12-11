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
    private readonly Func<ScriptDocument> _open;
    private ScriptDocument? _document;
    private CancellationTokenSource? _request;

    public CodeCompletion(CodeEditor editor, ScriptLanguageService service, Type globalsType)
        : this(editor, service, () => service.Open(globalsType))
    {
    }

    /// <param name="open">Opens this editor's document in the language service.</param>
    public CodeCompletion(CodeEditor editor, ScriptLanguageService service, Func<ScriptDocument> open)
    {
        _editor = editor;
        _service = service;
        _open = open;
        editor.Completion = this;
        if (editor.IsAttachedToVisualTree())
            _document = open();
        editor.TextArea.TextEntered += (_, e) =>
        {
            if (e.Text is not { Length: 1 } typed)
                return;
            if (typed[0] is '(' or ',')
                _ = ShowSignaturesAsync();
            else if (Window is null)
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
            else if (e.Key == Key.Space && e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift))
            {
                e.Handled = true;
                _ = ShowSignaturesAsync();
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        // While signature help is open it follows the caret, and closes once the caret leaves the parentheses.
        editor.TextArea.Caret.PositionChanged += (_, _) =>
        {
            if (Insight is not null)
                _ = ShowSignaturesAsync();
        };
        // Squiggles: 500 ms after typing stops (spec 4 §5).
        editor.TextArea.TextView.BackgroundRenderers.Add(Squiggles);
        _markerTimer = new DispatcherTimer { Interval = MarkerDelay };
        _markerTimer.Tick += (_, _) =>
        {
            _markerTimer.Stop();
            _ = RefreshMarkersAsync();
        };
        editor.TextChanged += (_, _) =>
        {
            _markerTimer.Stop();
            _markerTimer.Start();
        };
        // Hovering a squiggle shows its message in place of the editor's own tip.
        editor.TextArea.TextView.PointerMoved += (_, e) =>
        {
            _editorTip ??= ToolTip.GetTip(editor) ?? "";
            var position = editor.GetPositionFromPoint(e.GetPosition(editor));
            var offset = position is { } p ? editor.Document.GetOffset(p.Location) : -1;
            var marker = offset >= 0 ? Squiggles.At(offset) : null;
            if (marker is not null)
            {
                _hoverTimer.Stop();
                ToolTip.SetTip(editor, $"{marker.Id}: {marker.Message}"); // a squiggle's message wins over hover info
                return;
            }
            if (offset != _hoverOffset)
            {
                // Quick info after the pointer rests on an identifier for 500 ms (spec 4 §6).
                _hoverOffset = offset;
                ToolTip.SetTip(editor, _editorTip);
                _hoverTimer.Stop();
                if (offset >= 0)
                    _hoverTimer.Start();
            }
        };
        _hoverTimer.Tick += async (_, _) =>
        {
            _hoverTimer.Stop();
            var offset = _hoverOffset;
            var hover = await HoverTextAsync(offset);
            if (offset == _hoverOffset)
                ToolTip.SetTip(editor, hover ?? _editorTip);
        };
        editor.AttachedToVisualTree += (_, _) => _document ??= _open();
        editor.DetachedFromVisualTree += (_, _) => Close();
    }

    /// <summary>The open completion window, if any.</summary>
    public CompletionWindow? Window { get; private set; }

    /// <summary>How long typing must pause before squiggles refresh.</summary>
    public static readonly TimeSpan MarkerDelay = TimeSpan.FromMilliseconds(500);

    private readonly DispatcherTimer _markerTimer;
    private object? _editorTip;
    private CancellationTokenSource? _markers;

    private readonly DispatcherTimer _hoverTimer = new() { Interval = MarkerDelay };
    private int _hoverOffset = -1;

    /// <summary>The hover text for the identifier at <paramref name="offset"/>: signature, summary and parameter docs; null for none.</summary>
    public async Task<string?> HoverTextAsync(int offset)
    {
        if (_document is not { } document || offset < 0)
            return null;
        var text = _editor.Text;
        try
        {
            var info = await Task.Run(() => _service.GetQuickInfoAsync(document, text, offset));
            if (info is null)
                return null;
            return string.Join(Environment.NewLine, new[] { info.Signature, info.Summary }.Concat(info.Parameters).Where(l => l.Length > 0));
        }
        catch (InvalidOperationException)
        {
            return null; // the document closed meanwhile
        }
    }

    /// <summary>
    /// For F1 (spec 4 §6): the full type names whose help fits the symbol at the caret, best first.
    /// The caret may sit just after the name. Empty away from a symbol.
    /// </summary>
    public async Task<IReadOnlyList<string>> HelpTypesAtCaretAsync()
    {
        if (_document is not { } document)
            return [];
        var text = _editor.Text;
        var caret = _editor.CaretOffset;
        try
        {
            foreach (var offset in new[] { caret, caret - 1 }.Where(o => o >= 0))
                if (await Task.Run(() => _service.GetQuickInfoAsync(document, text, offset)) is { } info)
                    return info.HelpTypes;
        }
        catch (InvalidOperationException)
        {
            // the document closed meanwhile
        }
        return [];
    }

    /// <summary>The live diagnostics drawn under the text.</summary>
    public SquiggleRenderer Squiggles { get; } = new();

    /// <summary>Asks for diagnostics now (the timer calls this) and redraws the squiggles when they arrive.</summary>
    public async Task RefreshMarkersAsync()
    {
        if (_document is not { } document)
            return;
        _markers?.Cancel();
        var cancel = _markers = new CancellationTokenSource();
        var text = _editor.Text;
        IReadOnlyList<ScriptMarker> markers;
        try
        {
            markers = await Task.Run(() => _service.GetMarkersAsync(document, text, cancel.Token), cancel.Token);
        }
        catch (Exception e) when (e is OperationCanceledException or InvalidOperationException)
        {
            return;
        }
        if (cancel.IsCancellationRequested || _document != document || _editor.Text != text)
            return;
        Squiggles.Markers = markers;
        _editor.TextArea.TextView.InvalidateLayer(Squiggles.Layer);
    }

    /// <summary>The open signature help window, if any.</summary>
    public OverloadInsightWindow? Insight { get; private set; }

    /// <summary>The overloads shown in <see cref="Insight"/>.</summary>
    public IOverloadProvider? Overloads => Insight?.Provider;

    /// <summary>The latest signature help request, for tests.</summary>
    public Task PendingSignatures { get; private set; } = Task.CompletedTask;

    private CancellationTokenSource? _signatures;

    /// <summary>Shows (or refreshes, or closes) signature help for the argument list at the caret.</summary>
    public Task ShowSignaturesAsync() => PendingSignatures = RequestSignatures();

    private async Task RequestSignatures()
    {
        if (_document is not { } document)
            return;
        _signatures?.Cancel();
        var cancel = _signatures = new CancellationTokenSource();
        var text = _editor.Text;
        var caret = _editor.CaretOffset;
        ScriptSignatureHelp? help;
        try
        {
            help = await Task.Run(() => _service.GetSignatureHelpAsync(document, text, caret, cancel.Token), cancel.Token);
        }
        catch (Exception e) when (e is OperationCanceledException or InvalidOperationException)
        {
            return;
        }
        if (cancel.IsCancellationRequested || _document != document || _editor.Text != text || _editor.CaretOffset != caret)
            return;
        if (help is null)
        {
            Insight?.Close();
            return;
        }
        if (Insight is { Provider: SignatureList current } && current.Help.ListStart == help.ListStart)
        {
            current.Update(help);
            return;
        }
        Insight?.Close();
        var window = new OverloadInsightWindow(_editor.TextArea) { Provider = new SignatureList(help), CloseAutomatically = false };
        window.Closed += (_, _) =>
        {
            if (Insight == window)
                Insight = null;
        };
        Insight = window;
        window.Show();
    }

    /// <summary>
    /// Supplies what in-string completion may know about the world (spec 4 §7). Read on the UI thread
    /// when a request starts; null turns it off.
    /// </summary>
    public Func<WorldCompletionContext?>? WorldContext { get; set; }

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
        var world = WorldContext?.Invoke();
        ScriptCompletionList list;
        try
        {
            list = await Task.Run(async () =>
            {
                if (typed is { } c && !_service.ShouldTrigger(document, text, caret, c))
                    return ScriptCompletionList.Empty;
                return await _service.GetCompletionsAsync(document, text, caret, typed, cancel.Token, world).ConfigureAwait(false);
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
        _signatures?.Cancel();
        _markers?.Cancel();
        _markerTimer.Stop();
        _hoverTimer.Stop();
        Window?.Close();
        Insight?.Close();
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

    /// <summary>Overloads for the insight window: the current parameter is bold, its doc below the summary.</summary>
    private sealed class SignatureList(ScriptSignatureHelp help) : IOverloadProvider
    {
        private int _index = help.Selected;

        public ScriptSignatureHelp Help { get; private set; } = help;
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

        public int Count => Help.Signatures.Length;
        public string? CurrentIndexText => Count > 1 ? $"{_index + 1} of {Count}" : null;
        private ScriptSignature Current => Help.Signatures[_index];

        public int SelectedIndex
        {
            get => _index;
            set
            {
                _index = Math.Clamp(value, 0, Count - 1);
                Changed();
            }
        }

        /// <summary>A refreshed answer for the same list keeps the overload the user picked.</summary>
        public void Update(ScriptSignatureHelp help)
        {
            var keep = Count == help.Signatures.Length;
            Help = help;
            _index = keep ? Math.Clamp(_index, 0, Count - 1) : help.Selected;
            Changed();
        }

        public object CurrentHeader
        {
            get
            {
                var block = new TextBlock { FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace"), FontSize = 12 };
                block.Inlines!.Add(new Avalonia.Controls.Documents.Run(Current.Prefix));
                for (var i = 0; i < Current.Parameters.Length; i++)
                {
                    if (i > 0)
                        block.Inlines.Add(new Avalonia.Controls.Documents.Run(", "));
                    block.Inlines.Add(new Avalonia.Controls.Documents.Run(Current.Parameters[i])
                    {
                        FontWeight = i == CurrentParameter ? FontWeight.Bold : FontWeight.Normal,
                    });
                }
                block.Inlines.Add(new Avalonia.Controls.Documents.Run(")"));
                return block;
            }
        }

        public object CurrentContent
        {
            get
            {
                var lines = new List<string>();
                if (Current.Summary.Length > 0)
                    lines.Add(Current.Summary);
                if (CurrentParameter is var p and >= 0 && Current.ParameterDocs[p].Length > 0)
                    lines.Add($"{Current.Parameters[p]}: {Current.ParameterDocs[p]}");
                return new TextBlock { Text = string.Join(Environment.NewLine, lines), TextWrapping = TextWrapping.Wrap, MaxWidth = 480 };
            }
        }

        /// <summary>The parameter the caret's argument maps to (the last one for <c>params</c>), or -1.</summary>
        public int CurrentParameter => Current.Parameters.Length == 0 ? -1 : Math.Min(Help.ArgumentIndex, Current.Parameters.Length - 1);

        private void Changed()
        {
            foreach (var name in new[] { nameof(SelectedIndex), nameof(CurrentIndexText), nameof(CurrentHeader), nameof(CurrentContent) })
                PropertyChanged?.Invoke(this, new(name));
        }
    }
}
