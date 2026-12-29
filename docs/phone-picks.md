# Picking a song on a phone

Finding a song with a guitar takes long, so a phone can do it: open **Pick a song** on https://rockhero.testpad.org, sign in with the
account that the game uses, and tap a song.

- **In the music library** the game goes to the song. Start it with the guitar as always. A search is cleared, a playlist is left, and
  the song is listed even when the filters or the selected set would hide it.
- **Anywhere else**, also during a song, the game remembers it, and the library opens on it. A new pick takes the place of the last one.
- The phone never starts a song.
- It needs the server and an account. With two games open on one account, the one that opened last gets the picks.

## How it works

`PhonePicks.cs` sends the names, artists, sources and hashes of the library to the server each time it was read. Then it keeps one request
waiting there, which is answered as soon as a song is picked. `MusicLibraryMenu.PickSong` selects it. After an error it tries again
every minute. The calls are in `docs/api.md` of the server repository, under "Picking a song on a phone".
