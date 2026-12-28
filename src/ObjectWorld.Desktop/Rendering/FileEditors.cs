using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using ObjectWorld.Core;
using ObjectWorld.Core.Documents;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Schema;
using ObjectWorld.Desktop.Views.Code;
using ObjectWorld.Desktop.Views.Markdown;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Avalonia;

namespace ObjectWorld.Desktop.Rendering;

/// <summary>The views of the built-in file types (Spec 41 §7). Nothing here runs a file: opening code only shows its text.</summary>
public static class BuiltInFileViews
{
    public static IExtensionBuilder AddBuiltInFileViews(this IExtensionBuilder builder)
    {
        foreach (var type in Hosting.BuiltInFileTypes.Text)
            builder.AddFileEditor(type.Id, f => new TextFileEditor((HostFileContext)f));
        return builder
            .AddFileEditor(TableFile.TypeId, f => new TableFileEditor((HostFileContext)f))
            .AddFileViewer(Hosting.BuiltInFileTypes.ImageId, f => new ImageFileViewer(f))
            .AddFileThumbnail(Hosting.BuiltInFileTypes.ImageId, ImageFileViewer.Thumbnail);
    }
}

/// <summary>Source with highlighting; a preview for Markdown and HTML; checks and formatting for JSON and XML.</summary>
public sealed class TextFileEditor : DockPanel, IDisposable
{
    private readonly HostFileContext _file;
    private readonly TextFileModel _model;
    private readonly CodeEditor _editor = new(language: null);
    private readonly MarkdownView _preview = new();
    private readonly ScrollViewer _previewScroll;
    private readonly Grid _panes = new() { ColumnDefinitions = new ColumnDefinitions("*,*") };
    private readonly Button _edit = new() { Content = "Edit" };
    private readonly Button _split = new() { Content = "Split" };
    private readonly Button _previewOnly = new() { Content = "Preview" };
    private readonly Button _format = new() { Content = "Format" };
    private readonly Button _asTable = new() { Content = "Open as table" };
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false, Margin = new Thickness(4) };
    private readonly TextBlock _warning = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false, Margin = new Thickness(4), Foreground = Brushes.DarkOrange, Text = DocumentText.SecretWarning };
    private readonly WrapPanel _conflict = new() { IsVisible = false, Margin = new Thickness(4) };
    private string _mode = "split";
    private string? _shownProblem;
    private bool _applying;
    private bool _disposed;

    public TextFileEditor(HostFileContext file)
    {
        _file = file;
        _model = file.ShareText();
        _previewScroll = new ScrollViewer { Content = _preview, Padding = new Thickness(8), HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        _editor.TextChanged += (_, _) =>
        {
            if (!_applying)
                _model.Type(_editor.Text);
        };
        _editor.TextArea.LostFocus += (_, _) => _model.Write();
        _preview.LinkClicked += (_, target) =>
        {
            if (MarkdownView.IsLink(target) && target.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                _file.OpenUrl?.Invoke(target);
        };
        _edit.Click += (_, _) => Mode = "edit";
        _split.Click += (_, _) => Mode = "split";
        _previewOnly.Click += (_, _) => Mode = "preview";
        _format.Click += (_, _) => Format();
        _asTable.Click += (_, _) => OpenAsTable();
        AutomationProperties.SetName(_editor, "File text");

        var load = new Button { Content = "Load the new version", Margin = new Thickness(8, 0, 4, 0) };
        load.Click += (_, _) => _model.LoadNew();
        var keep = new Button { Content = "Keep mine" };
        keep.Click += (_, _) => _model.KeepMine();
        _conflict.Children.Add(new TextBlock { Text = "The file was changed while you were typing.", VerticalAlignment = VerticalAlignment.Center });
        _conflict.Children.Add(load);
        _conflict.Children.Add(keep);

        var bar = new WrapPanel();
        foreach (var button in new[] { _edit, _split, _previewOnly, _format, _asTable })
        {
            button.Margin = new Thickness(0, 0, 4, 4);
            bar.Children.Add(button);
        }
        Grid.SetColumn(_previewScroll, 1);
        _panes.Children.Add(_editor);
        _panes.Children.Add(_previewScroll);
        foreach (var part in new Control[] { bar, _conflict, _message, _warning })
        {
            SetDock(part, Dock.Top);
            Children.Add(part);
        }
        Children.Add(_panes);
        _model.Changed += OnModelChanged;
        Refresh();
    }

    public CodeEditor Editor => _editor;
    public TextFileModel Model => _model;
    public string? PreviewText => _previewScroll.IsVisible ? _preview.Markdown : null;
    public string? Message => _message.IsVisible ? _message.Text : null;
    public bool ShowsSecretWarning => _warning.IsVisible;
    public bool AsksAboutConflict => _conflict.IsVisible;

    private string Kind => _file.TypeId ?? "";
    private bool CanPreview => Kind is SourceLanguages.Markdown or SourceLanguages.Html;

    /// <summary>edit, split or preview; only Markdown and HTML have a preview.</summary>
    public string Mode
    {
        get => CanPreview ? _mode : "edit";
        set
        {
            _mode = value;
            Refresh();
        }
    }

    private void OnModelChanged(object? sender, EventArgs e)
    {
        if (!_disposed)
            Refresh();
    }

    private void Refresh()
    {
        if (_editor.Text != _model.Text)
        {
            _applying = true;
            try { _editor.Text = _model.Text; }
            finally { _applying = false; }
        }
        _editor.IsReadOnly = !_model.CanEdit;
        _editor.SyntaxHighlighting = SourceHighlighting.For(Kind);
        var shown = _model.IsText;
        _editor.IsVisible = shown && Mode != "preview";
        _previewScroll.IsVisible = shown && Mode != "edit";
        _panes.ColumnDefinitions[0].Width = _editor.IsVisible ? GridLength.Star : new GridLength(0);
        _panes.ColumnDefinitions[1].Width = _previewScroll.IsVisible ? GridLength.Star : new GridLength(0);
        _edit.IsVisible = _split.IsVisible = _previewOnly.IsVisible = shown && CanPreview;
        _format.IsVisible = _model.CanEdit && Kind is SourceLanguages.Json or SourceLanguages.Xml;
        _asTable.IsVisible = shown && Kind == Hosting.BuiltInFileTypes.CsvId;
        _conflict.IsVisible = _model.HasConflict;
        if (_previewScroll.IsVisible)
            _preview.Markdown = Kind == SourceLanguages.Html ? DocumentText.HtmlToMarkdown(_model.Text) : _model.Text;
        _shownProblem = _model.Problem ?? Kind switch
        {
            SourceLanguages.Json => DocumentText.JsonProblem(_model.Text),
            SourceLanguages.Xml => DocumentText.XmlProblem(_model.Text),
            _ => null,
        };
        Show(_shownProblem);
        _warning.IsVisible = DocumentText.LooksLikeASecret(_model.Text);
    }

    private void Show(string? text)
    {
        _message.Text = text;
        _message.IsVisible = !string.IsNullOrEmpty(text);
    }

    public void Format()
    {
        try
        {
            var text = _model.Text;
            var formatted = Kind == SourceLanguages.Json ? DocumentText.FormatJson(text) : DocumentText.FormatXml(text);
            _model.Type(TextFormat.WithLineEndings(formatted, text));
            _model.Write();
        }
        catch (WorldException ex)
        {
            Show(ex.Message);
        }
    }

    /// <summary>Makes a table file beside the CSV file, which stays as it is; the first line names the columns.</summary>
    public void OpenAsTable()
    {
        var table = DocumentTable.Empty();
        string? problem = null;
        var grid = new TableGrid(() => true, _ => null, message => problem = message);
        if (grid.ImportCsv(_model.Text, header: true, replace: true))
        {
            table = grid.Table;
            problem = _file.CreateBeside($"{Path.GetFileNameWithoutExtension(_file.Name)}.{TableFile.Extension}", TableFile.TypeId, TableFile.Write(table));
        }
        Show(problem);
    }

    public void Dispose()
    {
        _disposed = true;
        _model.Changed -= OnModelChanged;
        _model.Dispose();
    }
}

/// <summary>Spec 34's typed grid on a table file. Each change is saved at once; another view's change is shown at once.</summary>
public sealed class TableFileEditor : DockPanel, IDisposable
{
    private readonly HostFileContext _file;
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false, Margin = new Thickness(4) };
    private bool _readable;
    private bool _saving;

    public TableFileEditor(HostFileContext file)
    {
        _file = file;
        Grid = new TableGrid(() => _readable && !_file.IsReadOnly, Store, Show);
        Grid.ExportRequested += (_, csv) => Show(_file.CreateBeside($"{Path.GetFileNameWithoutExtension(_file.Name)}.csv", Hosting.BuiltInFileTypes.CsvId, TextFormat.Utf8.GetBytes(csv)));
        SetDock(_message, Dock.Top);
        Children.Add(_message);
        Children.Add(new ScrollViewer { Content = Grid });
        _file.Changed += OnChanged;
        Load();
    }

    public TableGrid Grid { get; }
    public string? Message => _message.IsVisible ? _message.Text : null;

    private void OnChanged(object? sender, EventArgs e)
    {
        if (!_saving)
            Load();
    }

    private void Load()
    {
        var bytes = _file.ReadForEditor(out var error);
        var table = bytes is null ? null : bytes.Length == 0 ? DocumentTable.Empty() : TableFile.Read(bytes, out error);
        _readable = table is not null;
        Grid.IsVisible = _readable;
        Show(error);
        Grid.Table = table ?? DocumentTable.Empty();
    }

    private string? Store(DocumentTable table)
    {
        var bytes = TableFile.Write(table);
        if (bytes.Length > _file.MaxEditorBytes)
            return $"The table would be {WorldFileLimits.Describe(bytes.Length)}; an editor writes at most {WorldFileLimits.Describe(_file.MaxEditorBytes)}.";
        _saving = true;
        try { return _file.Save(bytes, out var error) ? null : error; }
        finally { _saving = false; }
    }

    private void Show(string? text)
    {
        _message.Text = text;
        _message.IsVisible = !string.IsNullOrEmpty(text);
    }

    public void Dispose() => _file.Changed -= OnChanged;
}

/// <summary>A picture, fitted to the space or zoomed. It is decoded in the background.</summary>
public sealed class ImageFileViewer : DockPanel, IDisposable
{
    /// <summary>The widest a picture is decoded; a wider one is shown scaled down.</summary>
    public const int MaxPixels = 8192;

    private readonly IFileContext _file;
    private readonly Image _image = new();
    private readonly ScrollViewer _scroll;
    private readonly TextBlock _message = new() { Margin = new Thickness(8), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _size = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0) };
    private double? _zoom;
    private int _loads;
    private bool _disposed;

    public ImageFileViewer(IFileContext file)
    {
        _file = file;
        _scroll = new ScrollViewer { Content = _image };
        var bar = new WrapPanel();
        void Add(string text, string name, Action act)
        {
            var button = new Button { Content = text, Margin = new Thickness(0, 0, 4, 4) };
            AutomationProperties.SetName(button, name);
            button.Click += (_, _) => act();
            bar.Children.Add(button);
        }
        Add("Fit", "Fit", () => Zoom = null);
        Add("100%", "Actual size", () => Zoom = 1);
        Add("−", "Zoom out", () => Zoom = Math.Max(0.05, (Zoom ?? 1) / 1.25));
        Add("+", "Zoom in", () => Zoom = Math.Min(16, (Zoom ?? 1) * 1.25));
        bar.Children.Add(_size);
        SetDock(bar, Dock.Top);
        SetDock(_message, Dock.Top);
        Children.Add(bar);
        Children.Add(_message);
        Children.Add(_scroll);
        _file.Changed += OnChanged;
        Loaded = LoadAsync();
    }

    /// <summary>Done when the picture is shown, or its problem is.</summary>
    public new Task Loaded { get; private set; }

    public Bitmap? Picture => _image.Source as Bitmap;
    public string? Message => _message.IsVisible ? _message.Text : null;

    /// <summary>1 is the picture's own size; null fits it to the space.</summary>
    public double? Zoom
    {
        get => _zoom;
        set
        {
            _zoom = value;
            Arrange();
        }
    }

    private void OnChanged(object? sender, EventArgs e) => Loaded = LoadAsync();

    private async Task LoadAsync()
    {
        var load = ++_loads;
        _message.Text = "Loading…";
        _message.IsVisible = true;
        Bitmap? picture = null;
        string? problem = null;
        try
        {
            // Opened here: the context belongs to the UI thread. Only the decoding is in the background.
            var stream = _file.OpenRead();
            picture = await Task.Run(() =>
            {
                using (stream)
                    return Decode(stream, MaxPixels);
            });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            problem = $"'{_file.Name}' can't be shown as a picture: {ex.Message}";
        }
        if (_disposed || load != _loads)
        {
            picture?.Dispose();
            return;
        }
        Picture?.Dispose();
        _image.Source = picture;
        _message.Text = problem;
        _message.IsVisible = problem is not null;
        _size.Text = picture is null ? "" : $"{picture.PixelSize.Width} × {picture.PixelSize.Height}";
        Arrange();
    }

    private void Arrange()
    {
        var bars = _zoom is null ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        _scroll.HorizontalScrollBarVisibility = _scroll.VerticalScrollBarVisibility = bars;
        _image.Stretch = _zoom is null ? Stretch.Uniform : Stretch.Fill;
        _image.StretchDirection = _zoom is null ? StretchDirection.DownOnly : StretchDirection.Both;
        _image.Width = _zoom is { } w && Picture is { } p ? p.PixelSize.Width * w : double.NaN;
        _image.Height = _zoom is { } h && Picture is { } q ? q.PixelSize.Height * h : double.NaN;
    }

    /// <summary>The picture at most <paramref name="pixels"/> wide and high. Its size is read first, so a huge one is never decoded whole.</summary>
    internal static Bitmap Decode(Stream stream, int pixels)
    {
        int width, height;
        using (var codec = SkiaSharp.SKCodec.Create(new SkiaSharp.SKManagedStream(stream, disposeManagedStream: false)) ?? throw new InvalidDataException("it isn't a picture this app knows."))
            (width, height) = (codec.Info.Width, codec.Info.Height);
        if ((long)width * height > 200_000_000)
            throw new InvalidDataException($"it is too large ({width} × {height}).");
        stream.Position = 0;
        return width <= pixels && height <= pixels ? new Bitmap(stream)
            : width >= height ? Bitmap.DecodeToWidth(stream, pixels) : Bitmap.DecodeToHeight(stream, pixels);
    }

    internal static IImage? Thumbnail(IFileContext file, int pixels, CancellationToken cancel)
    {
        using var stream = file.OpenRead();
        return Decode(stream, pixels);
    }

    public void Dispose()
    {
        _disposed = true;
        _file.Changed -= OnChanged;
        Picture?.Dispose();
        _image.Source = null;
    }
}
