using System.Text;
using ObjectWorld.Core.Files;

namespace ObjectWorld.Extensions.Music;

/// <summary>One song of a <see cref="Playlist"/>. The same file can be in it more than once, each time as a track of its own.</summary>
public sealed class Track
{
    public Track(string reference, string name, string? title, string? artist, bool mounted) =>
        (Reference, Name, Title, Artist, IsMounted) = (reference, name, Decoding.AudioFile.Plain(title), Decoding.AudioFile.Plain(artist), mounted);

    /// <summary>What finds the file: its path in the world, or the reference of a mounted item.</summary>
    public string Reference { get; }

    /// <summary>The name of the file.</summary>
    public string Name { get; }

    /// <summary>The title it was given; null to use what the file says.</summary>
    public string? Title { get; }

    /// <summary>The artist it was given; null to use what the file says.</summary>
    public string? Artist { get; }

    /// <summary>True for a file of a mounted folder.</summary>
    public bool IsMounted { get; }

    /// <summary>Why it can never be played, such as a web address; null for a file, whether it is there or not.</summary>
    public string? Problem => IsMounted ? null : ProblemOf(Reference);

    /// <summary>What to call it without opening it.</summary>
    public string Label => (Title ?? Path.GetFileNameWithoutExtension(Name)) is { Length: > 0 } title ? Artist is null ? title : $"{title} – {Artist}" : Name;

    internal static string? ProblemOf(string text)
    {
        if (text.Contains("://", StringComparison.Ordinal))
            return "This is a web address. Only files of the world can be played.";
        if (!text.StartsWith('/'))
            return "This isn't a file of the world. Their paths start with a slash.";
        try { return WorldPath.Split(text).Count == 0 ? "This is a folder." : null; }
        catch (WorldFileException ex) { return ex.Message; }
    }

    public override string ToString() => Label;
}

/// <summary>
/// An ordered list of songs, the only thing a player accepts: <c>Playlist.Of(Files.Get("/Music/song.mp3"))</c> for one song,
/// <c>Playlist.FromFolder(Files.Get("/Music"))</c> for a folder. Changing it while it plays changes what comes next. It can be used from any thread.
/// </summary>
public sealed class Playlist
{
    /// <summary>The most tracks a playlist has.</summary>
    public const int MaxTracks = 10_000;

    private const string Head = "#EXTM3U";
    private const string Info = "#EXTINF:";
    private const string ArtistTag = "#EXTART:";
    private const string MountedTag = "#OBJECTWORLD-MOUNTED:";

    private readonly Lock _lock = new();
    private Track[] _tracks = [];

    /// <summary>A playlist of these files.</summary>
    public static Playlist Of(params IFileItem[] files)
    {
        if (files.Length > MaxTracks)
            throw new InvalidOperationException($"A playlist has at most {MaxTracks:N0} tracks.");
        return new Playlist { _tracks = [.. files.Select(f => TrackOf(f, null, null))] };
    }

    /// <summary>The audio files directly in a folder, by name.</summary>
    public static Playlist FromFolder(IFileItem folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (!folder.IsFolder)
            throw new ArgumentException($"'{folder.Name}' is not a folder. Use Playlist.Of for files.", nameof(folder));
        return Of([.. folder.List().Where(f => !f.IsFolder && IsAudio(f.Name)).OrderBy(f => f.Name, WorldPath.Comparer).Take(MaxTracks)]);
    }

    /// <summary>Whether a name is that of an audio file.</summary>
    public static bool IsAudio(string name) => MusicExtension.AudioTypes.Any(t => t.Extensions.Contains(WorldPath.ExtensionOf(name).ToLowerInvariant()));

    public int Count => _tracks.Length;

    /// <summary>The tracks as they are now; later changes don't affect the list you got.</summary>
    public IReadOnlyList<Track> Tracks => Array.AsReadOnly(_tracks);

    /// <summary>The tracks changed. On the thread that changed them.</summary>
    public event Action? Changed;

    /// <summary>Adds a file at the end, with a title and artist if what the file says isn't right.</summary>
    public Track Add(IFileItem file, string? title = null, string? artist = null) => Insert(int.MaxValue, file, title, artist);

    /// <summary>Adds a file before the track with this index.</summary>
    public Track Insert(int index, IFileItem file, string? title = null, string? artist = null)
    {
        return Insert(index, TrackOf(file, title, artist));
    }

    private static Track TrackOf(IFileItem file, string? title, string? artist)
    {
        ArgumentNullException.ThrowIfNull(file);
        return file.IsFolder
            ? throw new ArgumentException($"'{file.Name}' is a folder. Use Playlist.FromFolder.", nameof(file))
            : new Track(file.Reference, file.Name, title, artist, file.IsMounted);
    }

    public Track Insert(int index, Track track)
    {
        Change(tracks =>
        {
            if (tracks.Count >= MaxTracks)
                throw new InvalidOperationException($"A playlist has at most {MaxTracks:N0} tracks.");
            tracks.Insert(index == int.MaxValue ? tracks.Count : index, track);
        });
        return track;
    }

    /// <summary>Takes out a track. False when it isn't in the playlist.</summary>
    public bool Remove(Track track)
    {
        var removed = false;
        Change(tracks => removed = tracks.Remove(track));
        return removed;
    }

    /// <summary>Takes out the track with this index.</summary>
    public void RemoveAt(int index) => Change(tracks => tracks.RemoveAt(index));

    /// <summary>Moves a track to another place, counted without it.</summary>
    public void Move(int from, int to) => Change(tracks =>
    {
        ArgumentOutOfRangeException.ThrowIfNegative(to);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(to, tracks.Count);
        var track = tracks[from];
        tracks.RemoveAt(from);
        tracks.Insert(to, track);
    });

    public void Clear() => Change(tracks => tracks.Clear());

    /// <summary>Takes over the tracks of another; those that are in both stay the same tracks, so what plays goes on.</summary>
    internal void Become(Playlist other) => Change(tracks =>
    {
        var old = tracks.GroupBy(t => (t.Reference, t.Title, t.Artist, t.IsMounted)).ToDictionary(g => g.Key, g => new Queue<Track>(g));
        tracks.Clear();
        tracks.AddRange(other._tracks.Select(t => old.TryGetValue((t.Reference, t.Title, t.Artist, t.IsMounted), out var same) && same.TryDequeue(out var kept) ? kept : t));
    });

    private void Change(Action<List<Track>> change)
    {
        lock (_lock)
        {
            var tracks = _tracks.ToList();
            change(tracks);
            _tracks = [.. tracks];
        }
        Changed?.Invoke();
    }

    // ---- Text ----

    /// <summary>
    /// The playlist as text (m3u8), for <c>App.Store</c>, state, or a file of the world. With mounted files in it, it only means something in the
    /// world or app it was made in, and must not be put in a file of the world: see <see cref="ToFileText"/>.
    /// </summary>
    public string ToText()
    {
        var text = new StringBuilder(Head).Append('\n');
        foreach (var track in _tracks)
        {
            if (track.IsMounted)
                text.Append(MountedTag).Append(Decoding.AudioFile.Plain(track.Name)).Append('\n');
            if (track.Artist is not null)
                text.Append(ArtistTag).Append(track.Artist).Append('\n');
            if (track.Title is not null)
                text.Append(Info).Append("-1,").Append(track.Title).Append('\n');
            text.Append(track.Reference).Append('\n');
        }
        return text.ToString();
    }

    /// <summary>The text for a playlist file of the world, which holds files of the world only.</summary>
    /// <exception cref="InvalidOperationException">There are mounted files in it.</exception>
    public string ToFileText() => _tracks.FirstOrDefault(t => t.IsMounted) is { } mounted
        ? throw new InvalidOperationException($"'{mounted.Name}' is in a mounted folder. A playlist in the world can only have files of the world: copy it into the world first.")
        : ToText();

    /// <summary>Reads what <see cref="ToText"/> wrote, or any m3u8. Lines that can't be played stay in it, with a <see cref="Track.Problem"/>.</summary>
    /// <exception cref="FormatException">There are too many tracks.</exception>
    public static Playlist Parse(string text) => Parse(text, mounts: true);

    /// <summary>Reads a playlist file of the world: a mounted reference in it is no file.</summary>
    public static Playlist ParseFile(string text) => Parse(text, mounts: false);

    private static Playlist Parse(string text, bool mounts)
    {
        ArgumentNullException.ThrowIfNull(text);
        var tracks = new List<Track>();
        string? title = null, artist = null, mounted = null;
        foreach (var each in text.TrimStart('\uFEFF').AsSpan().EnumerateLines())
        {
            var line = each.Trim();
            if (line.IsEmpty)
                continue;
            if (line[0] == '#')
            {
                if (line.StartsWith(Info, StringComparison.OrdinalIgnoreCase) && line.IndexOf(',') is >= 0 and var comma)
                    title = line[(comma + 1)..].ToString();
                else if (line.StartsWith(ArtistTag, StringComparison.OrdinalIgnoreCase))
                    artist = line[ArtistTag.Length..].ToString();
                else if (mounts && line.StartsWith(MountedTag, StringComparison.Ordinal))
                    mounted = line[MountedTag.Length..].ToString();
                continue;
            }
            if (tracks.Count == MaxTracks)
                throw new FormatException($"A playlist has at most {MaxTracks:N0} tracks.");
            var reference = line.ToString();
            var isMounted = mounted is not null && ObjectWorld.Core.Mounts.MountReference.IsIn(Core.Values.WorldValue.Of(reference));
            tracks.Add(new Track(reference, isMounted ? mounted! : reference[(reference.TrimEnd('/').LastIndexOf('/') + 1)..], title, artist, isMounted));
            (title, artist, mounted) = (null, null, null);
        }
        return new Playlist { _tracks = [.. tracks] };
    }

    public override string ToString() => Count == 1 ? "1 track" : $"{Count:N0} tracks";
}
