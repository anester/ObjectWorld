---
id: objectworld.music/overview
keywords: music, audio, sound, mp3, ogg, opus, flac, wav, aiff, m4a, aac, wma, song, playlist, m3u8
order: 0
---
# Music

Audio files in a world have types of their own: MP3, Ogg Vorbis, Opus, FLAC, WAV, AIFF, AAC, ALAC and WMA.
**Import** them in the [Files pane](help:shell/files).

What a file is, is seen from its contents, not from its name. FLAC, AAC, ALAC and WMA are read by Windows, so
they need a Windows that has a decoder for them.

The [Music player](help:objectworld.music/player) plays them. To just hear one, double-click it in the Files pane, or
select several, or a folder, and choose **Play**. That also works for folders of this computer, and the player window
isn't part of any world: scripts don't learn what you play there.

## Playlists

A **playlist** file (`.m3u8`, under **New** in the Files pane) is a list of songs of the world. Its editor adds,
removes and reorders them. It can't have files of a mounted folder, because those are only on this computer: copy
them into the world first. Web addresses and paths outside the world are shown with a warning and never opened.

In a script a `Playlist` is made with `Playlist.Of(Files.Get("/Music/song.mp3"))` or
`Playlist.FromFolder(Files.Get("/Music"))`, or with `new Playlist()` and `Add`, also with items of a
[mount](help:scripting/mounts). Keep it with `ToText()` and `Playlist.Parse(text)`. It has at most 10,000 tracks.
