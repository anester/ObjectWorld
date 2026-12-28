---
id: objectworld.music/player
types: music.player
keywords: music, player, play, pause, stop, next, previous, shuffle, repeat, volume, mute, seek, playlist, song, sound
order: 10
---
# Music player

Plays a **playlist**, and nothing more: a list of songs, a search box or a library are made of ordinary objects.

- **playlist**: a playlist file (`.m3u8`) of the world. A script can load any other playlist; that one isn't saved.
- **volume** (0 to 100), **shuffle** and **repeat** (`none`, `all`, `one`).
- **showPlaylist** shows the tracks: double-click one, or press Enter, to play it. **compact** puts everything in one row.
- **showControls** off hides it all, for buttons of your own.

Space plays and pauses, and Left and Right go five seconds back and on. A track that can't be played gets a ⚠ and is
skipped; point at it to see why.

It plays in interact and run mode. Going to design mode, closing its window or turning on safe mode pauses it, and
opening a world never starts it. In a world you haven't trusted, only your own click does.

`title`, `artist`, `position`, `duration` (both in seconds), `playing`, `index`, `muted` and `lastError` are for
bindings, and aren't saved.

## Scripts

`MusicPlayerObject` has `Load(playlist)`, `Playlist`, `Play()`, `PlayAt(index)`, `Pause()`, `Stop()`, `Next()`,
`Previous()` and `Seek(seconds)`, and the properties above. `Load` takes only a `Playlist`: one song is a playlist of one.

```csharp
var player = World.Find<MusicPlayerObject>("Player");
player.Load(Playlist.FromFolder(Files.Get("/Music")));
player.Play();
```

From a [mount](help:scripting/mounts):

```csharp
var list = new Playlist();
await foreach (var item in Mounts["Music"].SearchAsync("queen"))
    if (Playlist.IsAudio(item.Name))
        list.Add(item);
World.Find<MusicPlayerObject>("Player").Load(list);
```

The sample **Music** is a small app made this way: a search box, a list, the player, and playlists saved in `App.Store`.

Changing the loaded playlist changes what plays next. What starts a track needs a trusted world and a player that is
shown in interact or run mode, and throws otherwise.

## Events

**TrackChanged** gets `{ title, artist, index }`, **StateChanged** `{ state }` (`playing`, `paused` or `stopped`),
**Failed** `{ name, error, index }`, and **Ended** runs at the end of the playlist.
