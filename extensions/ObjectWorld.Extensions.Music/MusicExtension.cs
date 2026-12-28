using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Extensibility.Help;
using ObjectWorld.Extensions.Music.Playback;

[assembly: ObjectWorldExtension(typeof(ObjectWorld.Extensions.Music.MusicExtension))]

namespace ObjectWorld.Extensions.Music;

/// <summary>Plays playlists (Spec 43). There is no library or playlist manager here: those are made of ordinary objects and scripts.</summary>
public sealed class MusicExtension(Func<ISoundOutput> output) : IObjectWorldExtension
{
    /// <summary>What the host makes: it plays through Windows. No device is opened before something plays.</summary>
    public MusicExtension() : this(() => new WindowsOutput()) { }

    /// <summary>The audio file types. They can be imported, not created.</summary>
    public static IReadOnlyList<FileTypeDefinition> AudioTypes { get; } =
    [
        new("music.mp3", "MP3 audio", ["mp3"]),
        new("music.ogg", "Ogg audio", ["ogg", "oga"]),
        new("music.opus", "Opus audio", ["opus"]),
        new("music.flac", "FLAC audio", ["flac"]),
        new("music.wav", "WAV audio", ["wav"]),
        new("music.aiff", "AIFF audio", ["aif", "aiff"]),
        new("music.m4a", "AAC or ALAC audio", ["m4a", "aac"]),
        new("music.wma", "Windows Media audio", ["wma"]),
    ];

    /// <summary>A playlist as a file of the world.</summary>
    public static FileTypeDefinition PlaylistType { get; } = new("music.playlist", "Playlist", ["m3u8"]) { Template = () => "#EXTM3U\n"u8.ToArray() };

    public void Register(IExtensionBuilder builder)
    {
        builder.AddType(PlayerType.Definition)
            .WithHandle((world, id) => new MusicPlayerObject(world, id))
            .WithRuntime(context => new PlayerRuntime(context, output()));
        builder.AddRenderer(PlayerType.TypeKey, (context, id) => new PlayerView(context, id));
        builder.AddScriptImport("ObjectWorld.Extensions.Music");
        foreach (var type in AudioTypes)
            builder.AddFileType(type);
        builder.AddFileType(PlaylistType);
        builder.AddFileViewer(PlaylistType.Id, file => new PlaylistEditor(file));
        builder.AddFileEditor(PlaylistType.Id, file => new PlaylistEditor(file));
        var settings = new PlayerSettings(); // of the window, for as long as the app runs
        builder.AddFileSetView(new FileSetViewDefinition("player", "Music player", "Play", [.. AudioTypes.Select(t => t.Id)],
            () => new PlayerWindowView(output(), settings, now => settings = now)));
        builder.AddHelpResources(typeof(MusicExtension).Assembly);
    }
}
