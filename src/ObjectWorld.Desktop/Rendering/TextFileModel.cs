using System.Text;
using Avalonia.Threading;
using ObjectWorld.Core.Files;
using ObjectWorld.Extensibility.Avalonia;

namespace ObjectWorld.Desktop.Rendering;

/// <summary>
/// The text of one open file (Spec 41 §7), shared by all its editors, so two of them never fight. Typing is written after a pause, when
/// an editor loses focus and before a save. When the file changes underneath typing that isn't written yet, nothing is written until
/// the user has chosen <see cref="LoadNew"/> or <see cref="KeepMine"/>. UI thread only.
/// </summary>
public sealed class TextFileModel : IDisposable
{
    public static readonly TimeSpan Pause = TimeSpan.FromSeconds(1);

    private readonly HostFileContext _file;
    private readonly DispatcherTimer _timer = new() { Interval = Pause };
    private byte[] _stored = [];
    private bool _writing;

    public TextFileModel(HostFileContext file)
    {
        _file = file;
        _timer.Tick += (_, _) => Write();
        _file.Changed += OnFileChanged;
        Load();
    }

    /// <summary>The text as typed, also when it isn't written yet.</summary>
    public string Text { get; private set; } = "";

    public TextFormat Format { get; private set; } = TextFormat.Utf8;

    /// <summary>False when the file couldn't be read as text; <see cref="Problem"/> says why and nothing is ever written.</summary>
    public bool IsText { get; private set; }

    public bool CanEdit => IsText && !_file.IsReadOnly;

    /// <summary>There is typing that isn't in the file yet.</summary>
    public bool IsDirty { get; private set; }

    /// <summary>The file changed while there was typing: the user has to choose.</summary>
    public bool HasConflict { get; private set; }

    /// <summary>Why the file can't be shown or the last write was refused.</summary>
    public string? Problem { get; private set; }

    /// <summary>Anything above changed.</summary>
    public event EventHandler? Changed;

    public void Type(string text)
    {
        if (text == Text || !CanEdit)
            return;
        Text = text;
        IsDirty = true;
        _timer.Stop();
        if (!HasConflict)
            _timer.Start();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Writes the typing, if any. False when it is still unwritten: refused, or waiting for the user's choice.</summary>
    public bool Write()
    {
        _timer.Stop();
        if (!IsDirty)
            return true;
        if (HasConflict)
            return false;
        string? error;
        byte[] bytes = [];
        try
        {
            bytes = Format.GetBytes(Text);
            error = bytes.Length > _file.MaxEditorBytes
                ? $"The text is {WorldFileLimits.Describe(bytes.Length)}; an editor writes at most {WorldFileLimits.Describe(_file.MaxEditorBytes)}. It isn't saved."
                : null;
        }
        catch (EncoderFallbackException)
        {
            error = "The text has a character that can't be stored. It isn't saved.";
        }
        if (error is null)
        {
            _writing = true;
            try { _file.Save(bytes, out error); }
            finally { _writing = false; }
        }
        Problem = error;
        if (error is null)
        {
            _stored = bytes;
            IsDirty = false;
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return error is null;
    }

    /// <summary>Drops the typing and shows the file as it is now.</summary>
    public void LoadNew()
    {
        Load();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Writes the typing over what the file became.</summary>
    public void KeepMine()
    {
        HasConflict = false;
        Write();
    }

    private void OnFileChanged(object? sender, EventArgs e)
    {
        if (_writing)
            return;
        // A rename or the read-only setting: the contents are the same, so typing isn't touched.
        var now = _file.ReadForEditor(out _);
        if (now is null || !now.AsSpan().SequenceEqual(_stored) || !IsText)
        {
            if (IsDirty)
            {
                HasConflict = true;
                _timer.Stop();
            }
            else
                Load();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Load()
    {
        _timer.Stop();
        IsDirty = HasConflict = IsText = false;
        Text = "";
        var bytes = _file.ReadForEditor(out var error);
        Problem = error;
        if (bytes is null)
            return;
        _stored = bytes;
        IsText = TextFormat.TryRead(bytes, out var text, out var format);
        Format = format;
        if (IsText)
            Text = text;
        else
            Problem = $"'{_file.Name}' isn't text in UTF-8 or UTF-16, so it isn't shown. It is kept unchanged and can be exported.";
    }

    /// <summary>The editors using this. The last one to let go ends it.</summary>
    internal int Users { get; set; }

    internal Action? Closed { get; set; }

    /// <summary>
    /// Writes the typing for the last time. When the user hasn't chosen between it and the file's new contents, both are kept: the
    /// typing becomes a file beside it.
    /// </summary>
    internal void WriteBeforeClosing()
    {
        if (HasConflict)
        {
            var name = $"{Path.GetFileNameWithoutExtension(_file.Name)} (my changes){Path.GetExtension(_file.Name)}";
            try { Problem = _file.CreateBeside(name, _file.TypeId ?? "text", Format.GetBytes(Text)); }
            catch (EncoderFallbackException ex) { Problem = ex.Message; }
            if (Problem is null)
                LoadNew();
            return;
        }
        Write();
    }

    public void Dispose()
    {
        if (--Users > 0)
        {
            Write();
            return;
        }
        WriteBeforeClosing();
        _timer.Stop();
        _file.Changed -= OnFileChanged;
        Closed?.Invoke();
    }
}
