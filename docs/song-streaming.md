# Song streaming

An installed copy has a light file for every song: chart, album art and metadata, without audio or video. The rest comes from the Rock
Hero server when it is needed. What is in a light file, the requests and the reasons are in `docs/song-streaming.md` of the server
repository.

## For the player

- A song is downloaded when you choose it, usually while you choose a difficulty. If it isn't there yet, the loading screen shows how far it is.
- The songs that come next are downloaded too, also during a song: the rest of the career tier and the next one, the setlist, album or
  challenge run, and every song a tour offers. At most 10 ahead.
- Downloaded songs stay on the device, in 5 GB. Change that in the settings under **Songs > Song Downloads**. The song that wasn't played for the
  longest time goes first, and never one that is about to be played.
- Without the server, or without being signed in, the library shows only the songs on this device. The game says so once, with **Try
  Again**. It also looks for the server whenever the main menu opens, and shows everything again when it is back.
- A full song in the Songs folder is used as it is. The PC with the full library works as before.

## How it works

| Part | Where |
| --- | --- |
| What a light song is; audio, video and backgrounds come from the full song when it is here, the chart and art always from the light one | `FullSong` and `SngEntry` in YARG.Core |
| The cache in the folder `fullsongs` of the save folder, the queue, previews and menu music | `Assets/Script/Online/SongStore.cs` |
| Which songs to get when, waiting for one, and playing without the server | `Assets/Script/Song/SongDownloads.cs` |
| Menu music that plays while it arrives | `Assets/Script/Online/ArrivingStream.cs` and `MusicPlayer` |
| Streams without a known length | `CreateSourceUnchecked` in `BassX`: no seeking and no length, but the end is noticed |

- One download at a time, in the order of `SongStore.Want`. A song that is chosen interrupts another one, whose part is kept.
- **Tours** download a song before the gig starts, because a song that can't be loaded after that counts as failed.
- A song that can't be downloaded in the loading screen sends you back to the menu with the reason: at once when the server says no, and after
  20 seconds without progress.
- Previews and menu music are never kept. They can't be used for playing: they are one stereo track.

## Testing

`SongStoreTests` and `LightSongTests` cover the queue, the cache and light files. For the rest, run a test server with real `.sng` files,
install a copy with the installer, and drive it with [remote control](remote-control.md). A small proxy between them that slows down, cuts
off or never answers shows what a bad connection does.

## YARG.Core

Light songs needed changes in YARG.Core, which was the official version until then. Ours is on the branch `yarg-core` of
`https://github.com/axc97c/YARG`, because there is no separate fork, and `.gitmodules` points there. After a change in YARG.Core, push it there before
pushing the game:

```powershell
git -C YARG.Core push https://github.com/axc97c/YARG.git HEAD:refs/heads/yarg-core
```

When merging a new official version of the game, also merge the YARG.Core commit it uses into that branch.
