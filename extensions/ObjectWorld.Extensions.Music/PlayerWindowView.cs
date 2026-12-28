using Avalonia.Controls;
using ObjectWorld.Core.Files;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Extensions.Music.Playback;

namespace ObjectWorld.Extensions.Music;

/// <summary>
/// The player for files opened from a list of files (Spec 43 §6). It has no world and no object: the files are only here, so what the user
/// plays from their own folders is told to no script.
/// </summary>
public sealed class PlayerWindowView : IFileSetView
{
    private readonly PlayerControl _player = new();
    private readonly Action<PlayerSettings> _keep;

    // Replaced as one, and read on the engine's worker.
    private volatile IReadOnlyDictionary<string, IFileItem> _files = new Dictionary<string, IFileItem>();

    /// <param name="keep">Told of every change, so that the next window plays as loud.</param>
    public PlayerWindowView(ISoundOutput output, PlayerSettings settings, Action<PlayerSettings> keep)
    {
        _keep = keep;
        Engine = new MusicEngine(output, track => _files.GetValueOrDefault(track.Reference));
        _player.Changed += Use;
        _player.Engine = Engine;
        _player.Apply(settings);
        Use(settings);
        _player.AttachedToVisualTree += (_, _) => _player.Root.Focus();
    }

    public MusicEngine Engine { get; }
    public Control Control => _player;

    private void Use(PlayerSettings settings)
    {
        Engine.Volume = settings.Muted ? 0 : (float)(settings.Volume / 100);
        Engine.Shuffle = settings.Shuffle;
        Engine.Repeat = PlayerRuntime.ModeOf(settings.Repeat);
        _keep(settings);
    }

    /// <summary>Plays these files, from the first. The user asked for it by opening them.</summary>
    public void Show(IReadOnlyList<IFileItem> files)
    {
        _files = files.GroupBy(f => f.Reference).ToDictionary(g => g.Key, g => g.First());
        Engine.Load(Playlist.Of([.. files]));
        Engine.Play();
    }

    public void Dispose()
    {
        _player.Dispose();
        _ = Engine.DisposeAsync().AsTask(); // it lets go by itself; a slow drive mustn't hold up the window
    }
}
