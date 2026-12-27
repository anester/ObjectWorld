# Spec 43: Music extension

**Status:** agreed 2026-12-27. Depends on Specs 41 and 42.
**Idea:** a player control that plays a playlist, and nothing more. Libraries, playlist managers and the rest of a music app can already be built from ordinary objects and scripts; what's missing is a way to make sound.

| Task | State |
|---|---|
| 43.1 Extension, audio file types and packages | Not started |
| 43.2 Decoders | Not started |
| 43.3 The playlist | Not started |
| 43.4 The playback engine | Not started |
| 43.5 The Player control and its script handle | Not started |
| 43.6 Opening audio from the Files pane | Not started |
| 43.7 Sample, help, checks | Not started |

## 1. The extension (43.1)

`extensions/ObjectWorld.Extensions.Music`, ID `objectworld.music`, wired like Charts, with its own tests project. It uses only the public SDK. It adds the audio file types of §2 and the playlist
type of §3 to Spec 41's registry. Audio can be imported, not created.

## 2. Formats (43.2)

"All freely available codecs" means: every common format with a decoder whose licence this project allows (MIT, Apache-2.0, BSD), plus whatever Windows itself can decode.

| Format | File extensions | Decoder |
|---|---|---|
| MP3 | mp3 | NLayer |
| Ogg Vorbis | ogg, oga | NVorbis |
| Opus | opus, and ogg holding Opus | Concentus, with its Ogg reader |
| FLAC | flac | a managed decoder if one qualifies, else Windows |
| WAV, AIFF | wav, aif, aiff | NAudio |
| AAC, ALAC, WMA | m4a, aac, wma | Windows (Media Foundation), through NAudio |

- Output is through NAudio. **Check the licence of every package, and of what it brings in, before adding it.** Pin them, update the lock files and add them to `THIRD-PARTY-NOTICES.md`. No LGPL or GPL, so no FFmpeg and no TagLib.
  If a named package doesn't qualify or doesn't work, use Windows for that format, or leave it out, and log it.
- The format is recognized from the contents, not only the name.
- Decoders sit behind one interface (`IAudioDecoder`: can it read this, open a stream, format, duration, read samples, seek), in a list, so adding a format later is one class.
- A file that can't be decoded says why ("Windows on this computer has no decoder for this file") and counts as failed (§4).

## 3. The playlist (43.3)

**The player accepts only a playlist.** One song is a playlist of one.

- A `Playlist` is an ordered list of tracks. A track is a world file, or a mounted item or its saved reference (Spec 42 §6), with an optional title and artist.

```csharp
player.Load(Playlist.Of(Files.Get("/Music/song.mp3")));      // one file
player.Load(Playlist.FromFolder(Files.Get("/Music")));        // audio files in a folder, by name

var list = new Playlist();                                    // from a mounted folder
await foreach (var item in Mounts["Music"].SearchAsync("queen")) list.Add(item);
player.Load(list);
player.Play();
```

- `Add`, `Insert`, `Remove`, `Move`, `Clear`, `Count` and `Tracks`. Changing the loaded playlist changes what plays next; removing the playing track moves on to the next one.
- `ToText()` and `Playlist.Parse(text)`, to keep any playlist in `App.Store` or state.
- **As a world file:** `m3u8`, a new-able file type with a small list editor (add, remove, reorder). It holds world files only, as paths; adding a mounted item is refused with a message, since a world must not depend
  on one. Lines that are web addresses or paths outside the world are shown as unusable and never opened.
- Limit: 10,000 tracks.

## 4. Playback (43.4)

- Play, pause, stop, next, previous (back to the start of the track when more than three seconds in), seek, volume, mute, shuffle, and repeat (none, one, all). Shuffle plays every track once before repeating, and Previous follows the order actually played.
- Reads from streams, off the UI thread, and never holds a whole file in memory. Position is reported about four times a second, only while playing.
- **A track that can't be opened or decoded** raises `Failed`, is marked in the list, and is skipped. If no track in the playlist works, it stops; it doesn't loop.
- **It always lets go:** closing the control, app instance, world or ObjectWorld stops the sound and closes the file. A deleted file, an unplugged drive or a lost sound device gives a message, never a crash. If the default sound device changes, it carries on there or pauses.
- Nothing plays by itself when a world opens, in design mode, in safe mode or in an untrusted world. The user's own click in the player always works.
- Output is behind an interface, so tests use a fake with its own clock.

## 5. The Player control (43.5)

- Type `music.player`, visual. Buttons for previous, play or pause, stop, next, shuffle and repeat; a seek bar with elapsed and total time; volume and mute; the title and artist; and the playlist, where a double-click plays a track.
- Properties: `playlist` (an `m3u8` world file, optional), `volume`, `shuffle`, `repeat`, `showPlaylist` and `compact` (one row). Runtime-only, for bindings: `title`, `artist`, `position`, `duration`, `playing`, `index` and `lastError`.
  A playlist loaded by a script is not saved with the world.
- `showControls` off hides it all, so an author can build their own buttons on the script handle.
- Events: `TrackChanged`, `Ended` (the end of the playlist), `Failed` and `StateChanged`.
- Script handle `MusicPlayerObject`: `Load(Playlist)`, `Playlist`, `Play()`, `PlayAt(index)`, `Pause`, `Stop`, `Next`, `Previous`, `Seek`, and the properties above. There is no method that takes a file or a path.
- Title and artist come from the track if given, else from the file's own tags where the decoder or a small reader (ID3v1 and v2, Vorbis comments) offers them, else the file name. Tag text is untrusted: plain, and cut to 200 characters.
- Space plays and pauses, and Left and Right seek, when it has focus. All buttons have automation names.

## 6. From the Files pane (43.6)

- Double-clicking an audio file, in the world or any mount, opens a small player window with a playlist of one. **Play** on several files, or on a folder, plays them as a playlist. Opening another reuses the window.
- That window belongs to ObjectWorld, not the world, so what is played from a personal mount stays invisible to scripts (Spec 42 §3).

## 7. Sample (43.7)

`samples/music.oworld.json`: one small app, "Music", showing how little is needed: the **required** mount `Music`, a search box, a list of what was found, the Player, and saved playlists in `App.Store` with a few lines of script. The world opens;
the app asks for the folder when it is launched (Spec 42 §5). It has to behave under all four of Spec 42's test mounts. No music comes with it.

## 8. Not included

A library with artists and albums, cover art, editing tags, internet radio and streaming, equalizer, gapless playback and crossfade, lyrics, media keys, video, FFmpeg, and rare formats without a suitable decoder (such as WavPack, Musepack, Speex and APE).

## 9. Checks

- Engine with the fake output: every control of §4, shuffle and repeat orders, editing the playlist while it plays, failures, all tracks failing, and letting go of the file.
- Playlist: text and `m3u8` round trips, a refused mounted item, web and outside paths never opened, missing files.
- Test audio is **generated**: short tones, with no recorded music in the repository. An encoder used only by the tests must have an allowed licence too; a format with no such encoder uses a tiny tone made for this project, or is listed for the hand check.
- Broken, empty and cut-off files of each format give a message, in bounded time and memory.
- GitHub's runner has no sound device and may lack Media Foundation. Tests of the managed decoders must not need either; the few that do detect it and skip.
- The saved world has no reference to a mounted file after playing one.
- UI Automation walk with a generated wav under `%TEMP%` at volume 0: open, play, pause, next, close.
- **For the user's hand check:** real sound in each format, seeking, unplugging headphones or a drive while playing, long playlists.
