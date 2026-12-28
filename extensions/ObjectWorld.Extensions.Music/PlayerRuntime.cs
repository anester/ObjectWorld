using System.Collections.Immutable;
using System.Text;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensions.Music.Playback;
using Keys = ObjectWorld.Extensions.Music.PlayerType.Keys;

namespace ObjectWorld.Extensions.Music;

/// <summary>
/// What a Player plays with (Spec 43 §4, §5): its engine, kept in step with the object's properties. A script can start it only while the
/// world is trusted and the control is shown in interact mode; the user's click in the control goes straight to the engine.
/// </summary>
public sealed class PlayerRuntime : IObjectRuntime
{
    public const string NotNow = "The player plays only in interact and run mode, once the world is trusted.";

    private readonly ObjectRuntimeContext _context;
    private readonly WorldFileAccess _own;
    private readonly Lock _lock = new();
    private object? _view; // what shows it now
    private bool _wasShown, _live, _trusted;
    private Action<MusicEngine>? _waiting; // asked before the control was there, as when a world opens

    // On the dispatcher.
    private Dictionary<string, WorldValue>? _written;
    private string? _fileError;
    private string _reference = "";
    private string? _hash;
    private bool _disposed;

    // The playlist of the file, and the files its paths are in. Read on the engine's worker.
    private sealed record FromFile(Playlist Playlist, WorldFileAccess Files);

    private volatile FromFile? _fromFile;

    public PlayerRuntime(ObjectRuntimeContext context, ISoundOutput output)
    {
        _context = context;
        _own = new WorldFileAccess(context.World);
        _trusted = context.Services.IsTrusted;
        Engine = new MusicEngine(output, Find);
        Engine.Changed += status => Post(() => Write(status));
        Engine.TrackChanged += status =>
        {
            if (status.Track is not null)
                Raise(PlayerType.TrackChangedSlot, ("title", WorldValue.Of(status.Title ?? "")), ("artist", WorldValue.Of(status.Artist ?? "")), ("index", WorldValue.Of((long)status.Index)));
        };
        Engine.StateChanged += status => Raise(PlayerType.StateChangedSlot, ("state", WorldValue.Of(status.State.ToString().ToLowerInvariant())));
        Engine.Ended += () => Raise(PlayerType.EndedSlot);
        Engine.Failed += (track, error) =>
            Raise(PlayerType.FailedSlot, ("name", WorldValue.Of(track.Name)), ("error", WorldValue.Of(error)), ("index", WorldValue.Of((long)Engine.Playlist.Tracks.ToList().IndexOf(track))));
        context.Services.TrustChanged += OnTrustChanged;
        if (context.World.TryGetSnapshot(context.Id) is { } snapshot)
            Apply(snapshot);
        Post(() =>
        {
            _own.Changed += OnFilesChanged;
            context.World.WorldFiles.Changed += OnFilesChanged;
            ReadFile();
        });
    }

    public MusicEngine Engine { get; }

    // ---- Who may start it ----

    /// <summary>A control shows it now; <paramref name="live"/> in interact mode. Turning that off pauses.</summary>
    public void Show(object view, bool live)
    {
        Action<MusicEngine>? waiting;
        lock (_lock)
        {
            if (_live && !live)
                Engine.Pause();
            (_view, _wasShown, _live) = (view, true, live);
            waiting = live && _context.Services.IsTrusted ? _waiting : null;
            _waiting = null;
        }
        waiting?.Invoke(Engine);
    }

    /// <summary>This control is gone. Nothing happens when another one shows it already.</summary>
    public void Hide(object view)
    {
        lock (_lock)
        {
            if (_view != view)
                return;
            (_view, _live) = (null, false);
        }
        Engine.Pause();
    }

    /// <exception cref="InvalidOperationException">Nothing may play now.</exception>
    public void PlayForScript(Action<MusicEngine> play)
    {
        lock (_lock)
        {
            if (!_context.Services.IsTrusted || _wasShown && !_live)
                throw new InvalidOperationException(NotNow);
            if (!_wasShown)
            {
                _waiting = play;
                return;
            }
        }
        play(Engine);
    }

    public void StopForScript(Action<MusicEngine> stop)
    {
        lock (_lock)
            _waiting = null;
        stop(Engine);
    }

    private void OnTrustChanged(object? sender, EventArgs e)
    {
        lock (_lock)
        {
            var trusted = _context.Services.IsTrusted;
            if (_trusted && !trusted) // safe mode was turned on
                Engine.Pause();
            _trusted = trusted;
        }
    }

    // ---- Properties ----

    public void OnPropertiesChanged(ObjectSnapshot snapshot, IReadOnlyList<string> keys)
    {
        Apply(snapshot);
        if (keys.Contains(Keys.Playlist))
            ReadFile();
    }

    private void Apply(ObjectSnapshot snapshot)
    {
        Engine.Volume = snapshot.GetProperty(Keys.Muted).AsBool() ? 0 : (float)(snapshot.GetProperty(Keys.Volume).AsDouble() / 100);
        Engine.Shuffle = snapshot.GetProperty(Keys.Shuffle).AsBool();
        Engine.Repeat = ModeOf(snapshot.GetProperty(Keys.Repeat).AsString());
    }

    internal static RepeatMode ModeOf(string repeat) => repeat.ToLowerInvariant() switch { "one" => RepeatMode.One, "all" => RepeatMode.All, _ => RepeatMode.None };

    private void Post(Action action) => _context.World.Dispatcher.Post(() =>
    {
        if (!_disposed && !_context.World.IsClosed && _context.World.Contains(_context.Id))
            action();
    });

    private void Raise(string slot, params (string Key, WorldValue Value)[] data) =>
        Post(() => _context.Events.Raise(_context.Id, slot, data.Length == 0 ? null : WorldValue.Map(data.ToDictionary(d => d.Key, d => d.Value))));

    private void Write(PlayStatus status)
    {
        var values = new Dictionary<string, WorldValue>
        {
            [Keys.Title] = WorldValue.Of(status.Title ?? ""),
            [Keys.Artist] = WorldValue.Of(status.Artist ?? ""),
            [Keys.Position] = WorldValue.Of(Math.Round(status.Position.TotalSeconds, 2)),
            [Keys.Duration] = WorldValue.Of(Math.Round(status.Duration?.TotalSeconds ?? 0, 2)),
            [Keys.Playing] = WorldValue.Of(status.State == PlayState.Playing),
            [Keys.Index] = WorldValue.Of((long)status.Index),
            [Keys.LastError] = WorldValue.Of(status.Error ?? _fileError ?? ""),
        };
        if (_written is { } before && values.All(v => before[v.Key].Equals(v.Value)))
            return;
        _written = values;
        _context.World.Execute(new SetPropertiesCommand(_context.Id, values));
    }

    // ---- Files ----

    /// <summary>On the engine's worker.</summary>
    private IFileItem? Find(Track track) => _fromFile is { } file && ReferenceEquals(file.Playlist, Engine.Playlist)
        ? file.Files.Files.At(track.Reference) is null ? null : new WorldFileItem(file.Files, track.Reference)
        : _context.World.FindFile(track.Reference);

    private void OnFilesChanged(ImmutableArray<FileChange> changes, object? by)
    {
        if (!_disposed && _reference.Length > 0)
            ReadFile();
    }

    /// <summary>Loads the playlist file of the property, or takes over what changed in it.</summary>
    private void ReadFile()
    {
        var reference = _context.World.GetSnapshot(_context.Id).GetProperty(Keys.Playlist).AsString();
        var another = reference != _reference;
        var had = _fromFile;
        _reference = reference;
        if (another)
            _hash = null;
        if (!FileReference.TryParse(reference, out var file))
        {
            _fileError = null;
            _fromFile = null;
            if (had is not null && ReferenceEquals(Engine.Playlist, had.Playlist))
                Engine.Load(new Playlist());
            Write(Engine.Status);
            return;
        }
        var files = file.OfWorld ? _context.World.WorldFiles : _own;
        try
        {
            if (files.Files.Find(file.Id) is not { IsFolder: false, Content: { } content } entry || files.Files.IsDeleted(entry.Id))
                throw new WorldFileException("The playlist file is missing.");
            if (content.Hash == _hash)
                return;
            using var stream = files.Open(content);
            if (stream.Length > PlaylistEditor.MaxBytes)
                throw new FormatException("The file is too large for a playlist.");
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var list = Playlist.ParseFile(reader.ReadToEnd());
            _hash = content.Hash;
            _fileError = null;
            if (!another && had is not null)
                had.Playlist.Become(list); // also when a script loaded another one meanwhile: then it does nothing that is heard
            else
            {
                _fromFile = new FromFile(list, files);
                Engine.Load(list);
            }
        }
        catch (Exception ex) when (ex is IOException or FormatException or WorldFileException or UnauthorizedAccessException)
        {
            _hash = null;
            _fileError = ex.Message;
            if (another && had is not null && ReferenceEquals(Engine.Playlist, had.Playlist))
                Engine.Load(new Playlist());
            if (another)
                _fromFile = null;
        }
        Write(Engine.Status);
    }

    public ValueTask DisposeAsync()
    {
        _context.Services.TrustChanged -= OnTrustChanged;
        _context.World.Dispatcher.Post(() =>
        {
            _disposed = true;
            _own.Changed -= OnFilesChanged;
            _context.World.WorldFiles.Changed -= OnFilesChanged;
        });
        return Engine.DisposeAsync();
    }
}
