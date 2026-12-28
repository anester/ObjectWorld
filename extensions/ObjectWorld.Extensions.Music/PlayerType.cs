using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using static ObjectWorld.Core.Schema.PropertyDefinition;

namespace ObjectWorld.Extensions.Music;

/// <summary>The Player control's type (Spec 43 §5).</summary>
public static class PlayerType
{
    public const string TypeKey = "music.player";

    /// <summary>Another track plays; <c>Event.Data</c> is <c>{ title, artist, index }</c>.</summary>
    public const string TrackChangedSlot = "TrackChanged";

    /// <summary>The playlist came to its end.</summary>
    public const string EndedSlot = "Ended";

    /// <summary>A track can't be played; <c>Event.Data</c> is <c>{ name, error, index }</c>.</summary>
    public const string FailedSlot = "Failed";

    /// <summary>It plays, pauses or stops; <c>Event.Data</c> is <c>{ state }</c>.</summary>
    public const string StateChangedSlot = "StateChanged";

    public static class Keys
    {
        public const string Playlist = "playlist";
        public const string Volume = "volume";
        public const string Muted = "muted";
        public const string Shuffle = "shuffle";
        public const string Repeat = "repeat";
        public const string ShowControls = "showControls";
        public const string ShowPlaylist = "showPlaylist";
        public const string Compact = "compact";
        public const string Title = "title";
        public const string Artist = "artist";
        public const string Position = "position";
        public const string Duration = "duration";
        public const string Playing = "playing";
        public const string Index = "index";
        public const string LastError = "lastError";
    }

    /// <summary>What <c>repeat</c> can be, in the order the button goes through.</summary>
    public static readonly string[] RepeatModes = ["none", "all", "one"];

    public static ObjectTypeDefinition Definition { get; } = new(TypeKey, "Music player", isVisual: true, isUserCreatable: true, ContainmentKind.None,
        [
            .. BuiltInTypes.GeometryProperties(360, 300),
            new PropertyDefinition(Keys.Playlist, ValueKind.String, WorldValue.Of(""))
            {
                Description = "A playlist file (m3u8) of the world to play. A script can load any other playlist, which isn't saved.",
                WorldFile = true,
                WorldFileTypes = ["music.playlist"],
            },
            new PropertyDefinition(Keys.Volume, ValueKind.Double, WorldValue.Of(80.0), validator: Range(0, 100)) { Description = "How loud it plays, 0 to 100." },
            new PropertyDefinition(Keys.Shuffle, ValueKind.Bool, WorldValue.Of(false)) { Description = "Play every track once, in any order." },
            new PropertyDefinition(Keys.Repeat, ValueKind.String, WorldValue.Of("none"), validator: OneOf(RepeatModes))
            {
                Description = "none stops at the end of the playlist, all starts it over, one plays the same track again.",
            },
            new PropertyDefinition(Keys.ShowControls, ValueKind.Bool, WorldValue.Of(true))
            {
                Description = "Show the player. Off, nothing of it is seen, for buttons of your own that use its script handle.",
            },
            new PropertyDefinition(Keys.ShowPlaylist, ValueKind.Bool, WorldValue.Of(true)) { Description = "Show the list of tracks. Not shown in a compact player." },
            new PropertyDefinition(Keys.Compact, ValueKind.Bool, WorldValue.Of(false)) { Description = "Show everything in one row, without the list of tracks." },
            new PropertyDefinition(Keys.Muted, ValueKind.Bool, WorldValue.Of(false), persisted: false) { Description = "Whether the sound is off; not saved." },
            new PropertyDefinition(Keys.Title, ValueKind.String, WorldValue.Of(""), persisted: false) { Description = "The title of the current track; not saved." },
            new PropertyDefinition(Keys.Artist, ValueKind.String, WorldValue.Of(""), persisted: false) { Description = "The artist of the current track, if it is known; not saved." },
            new PropertyDefinition(Keys.Position, ValueKind.Double, WorldValue.Of(0.0), persisted: false) { Description = "How far the track is, in seconds; not saved." },
            new PropertyDefinition(Keys.Duration, ValueKind.Double, WorldValue.Of(0.0), persisted: false) { Description = "How long the track is, in seconds, or 0 when that isn't known; not saved." },
            new PropertyDefinition(Keys.Playing, ValueKind.Bool, WorldValue.Of(false), persisted: false) { Description = "Whether it plays now; not saved." },
            new PropertyDefinition(Keys.Index, ValueKind.Int, WorldValue.Of(-1L), persisted: false) { Description = "The place of the current track in the playlist, from 0, or -1; not saved." },
            new PropertyDefinition(Keys.LastError, ValueKind.String, WorldValue.Of(""), persisted: false) { Description = "Why something last didn't play; not saved." },
        ],
        [TrackChangedSlot, EndedSlot, FailedSlot, StateChangedSlot])
    {
        Category = "Media",
        Icon = "Play",
    };
}
