using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Help;

[assembly: ObjectWorldExtension(typeof(ObjectWorld.Extensions.Music.MusicExtension))]

namespace ObjectWorld.Extensions.Music;

/// <summary>Plays playlists (Spec 43). There is no library or playlist manager here: those are made of ordinary objects and scripts.</summary>
public sealed class MusicExtension : IObjectWorldExtension
{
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

    public void Register(IExtensionBuilder builder)
    {
        foreach (var type in AudioTypes)
            builder.AddFileType(type);
        builder.AddHelpResources(typeof(MusicExtension).Assembly);
    }
}
