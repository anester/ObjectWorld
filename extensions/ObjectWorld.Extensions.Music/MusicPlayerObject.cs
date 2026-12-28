using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;
using Keys = ObjectWorld.Extensions.Music.PlayerType.Keys;

namespace ObjectWorld.Extensions.Music;

/// <summary>Script handle for a Music player. It takes only a <see cref="Playlist"/>: one song is a playlist of one.</summary>
public sealed class MusicPlayerObject(WorldRuntime world, ObjectId id) : VisualObject(world, id)
{
    private PlayerRuntime Runtime => World.GetRuntime<PlayerRuntime>(Id);

    /// <summary>Stops, and takes another playlist. It isn't saved with the world: keep its <c>ToText()</c> for that. <see cref="Play"/> starts it.</summary>
    public void Load(Playlist playlist)
    {
        ArgumentNullException.ThrowIfNull(playlist);
        Runtime.Engine.Load(playlist);
    }

    /// <summary>The playlist that is loaded. Changing it changes what plays next.</summary>
    public Playlist Playlist => Runtime.Engine.Playlist;

    /// <summary>Goes on after a pause, or starts the current track, or the first. It needs a trusted world in interact or run mode.</summary>
    public void Play() => Runtime.PlayForScript(e => e.Play());

    /// <summary>Plays the track with this index, from 0.</summary>
    public void PlayAt(int index)
    {
        if (index < 0 || index >= Playlist.Count)
            throw new ArgumentOutOfRangeException(nameof(index), $"The playlist has {Playlist}; there is none at {index}.");
        Runtime.PlayForScript(e => e.PlayAt(index));
    }

    /// <summary>Pauses; <see cref="Play"/> goes on from there.</summary>
    public void Pause() => Runtime.StopForScript(e => e.Pause());

    /// <summary>Stops and closes the file.</summary>
    public void Stop() => Runtime.StopForScript(e => e.Stop());

    /// <summary>Plays the next track.</summary>
    public void Next() => Runtime.PlayForScript(e => e.Next());

    /// <summary>Back to the start of the track, or in its first three seconds to the track before it.</summary>
    public void Previous() => Runtime.PlayForScript(e => e.Previous());

    /// <summary>Goes to a place in the current track, in seconds from its start.</summary>
    public void Seek(double seconds)
    {
        if (!double.IsFinite(seconds))
            throw new ArgumentOutOfRangeException(nameof(seconds));
        Runtime.Engine.Seek(TimeSpan.FromSeconds(Math.Clamp(seconds, 0, 1e8)));
    }

    /// <summary>The playlist file of the world it plays, as <c>file:</c> and its ID, or "". See <see cref="Load"/> for any other playlist.</summary>
    public string PlaylistFile
    {
        get => GetString(Keys.Playlist);
        set => Set(Keys.Playlist, WorldValue.Of(value));
    }

    /// <summary>How loud it plays, 0 to 100.</summary>
    public double Volume
    {
        get => GetDouble(Keys.Volume);
        set => Set(Keys.Volume, WorldValue.Of(value));
    }

    /// <summary>Whether the sound is off. Not saved.</summary>
    public bool Muted
    {
        get => GetBool(Keys.Muted);
        set => Set(Keys.Muted, WorldValue.Of(value));
    }

    /// <summary>Plays every track once, in any order.</summary>
    public bool Shuffle
    {
        get => GetBool(Keys.Shuffle);
        set => Set(Keys.Shuffle, WorldValue.Of(value));
    }

    /// <summary>"none", "all" or "one".</summary>
    public string Repeat
    {
        get => GetString(Keys.Repeat);
        set => Set(Keys.Repeat, WorldValue.Of(value));
    }

    /// <summary>Whether anything of the player is seen.</summary>
    public bool ShowControls
    {
        get => GetBool(Keys.ShowControls);
        set => Set(Keys.ShowControls, WorldValue.Of(value));
    }

    /// <summary>Whether the list of tracks is shown.</summary>
    public bool ShowPlaylist
    {
        get => GetBool(Keys.ShowPlaylist);
        set => Set(Keys.ShowPlaylist, WorldValue.Of(value));
    }

    /// <summary>Whether everything is in one row.</summary>
    public bool Compact
    {
        get => GetBool(Keys.Compact);
        set => Set(Keys.Compact, WorldValue.Of(value));
    }

    /// <summary>The title of the current track, or "".</summary>
    public string Title => GetString(Keys.Title);

    /// <summary>The artist of the current track, or "" when it isn't known.</summary>
    public string Artist => GetString(Keys.Artist);

    /// <summary>How far the track is, in seconds; see <see cref="Seek"/>.</summary>
    public double Position => GetDouble(Keys.Position);

    /// <summary>How long the track is, in seconds, or 0 when that isn't known.</summary>
    public double Duration => GetDouble(Keys.Duration);

    /// <summary>Whether it plays now.</summary>
    public bool Playing => GetBool(Keys.Playing);

    /// <summary>The place of the current track in the playlist, from 0, or -1.</summary>
    public int Index => (int)GetInt(Keys.Index);

    /// <summary>Why something last didn't play, or "".</summary>
    public string LastError => GetString(Keys.LastError);
}
