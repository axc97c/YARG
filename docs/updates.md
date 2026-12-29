# Updates

The game can get new versions of itself, and new songs, venues, characters and so on, from the Rock Hero server at home. The server, the
installer and the sync library are in the RockHeroServer repository. This part looks for updates, shows them and installs them.

## For the player

- The main menu says it when there is something new, such as "New version, 12 songs, 3 venues". Press Blue there, on **Updates**.
- Press Green to update. You can leave the page and go on playing: the download goes on in the menus and pauses during a song.
- When it is ready, the page installs it. A new version of the game closes the game and starts it again.
- Songs and other files that you added yourself are never changed or removed. If one of them has the same name as a file from the server,
  yours stays.
- The first time, a copy that wasn't made by the installer asks for your name and password on the same page. Add your Songs folder in
  Settings first, because new songs go into the first one there.
- To move your songs, move the `Songs`, `Content` and `Data` folders and keep them next to each other. Then choose the new Songs folder in
  Settings and remove the old one there. Updates go to the new one. As long as the old one is in Settings it is used, also when its
  drive is away.
- If some files couldn't be updated, the page says which before it goes on with a new version of the game.
- When the server doesn't know this computer yet, a page says how to approve it: with a button that opens the browser, or
  with a QR code for a phone. It only appears for something that needs the server, such as
  opening **Updates** or playing a song that has to be downloaded. Going back closes it, and everything that is on this device still works.
- An account without songs still gets the game and the free venues. The page lists the songs that you don't have.
- Songs come as light files, without sound. See [song-streaming.md](song-streaming.md).

## How it works

| Part | Where |
| --- | --- |
| The sync library, as a DLL | `Assets/Plugins/RockHeroSync`, rebuilt by `Tools/sync-library/build.ps1` |
| The account and folders of this copy, signing in and out | `Assets/Script/Online/ServerConnection.cs` |
| Checking, downloading and installing, step by step | `Assets/Script/Online/Updater.cs`, with `UpdateRules` and `DownloadMeter` |
| When that may happen in this game, and reading everything again afterwards | `Assets/Script/Menu/Updates/GameUpdater.cs` |
| The page for approving this computer | `Assets/Script/Menu/Updates/DeviceApprovalPage.cs`, with the rules in `DeviceApproval` of the library |
| The notice, the page and the texts | `Assets/Script/Menu/Updates`, texts under `Menu.Updates` in `en-US.json` |

1. **Check.** When the main menu appears, at most every 10 minutes, and never during a song. It compares lists on another thread. The Updates
   page compares with the disk as well, so it can differ from the notice.
2. **Download.** Everything goes to `.rockhero-sync` in the Songs, Content, Data and game folders. Nothing that the game uses changes, so
   this is safe in every menu.
3. **Install the content.** Only from the Updates page, behind the loading screen. Music and previews are off there, so no file is open.
   Then the library is scanned as with "Scan Songs", which also reads albums, challenges, sets and achievements again. Tours, venues,
   characters and instruments are read from their folders whenever they are needed.
4. **Update the game.** The game starts `Updater/RockHeroSetup.exe` (`Updater/RockHeroSetup` on a Mac) in its own folder and quits. The installer waits for that, puts the
   downloaded files in place, and starts the game with the same arguments.

A copy is connected when `account.json` has a key, and `install.json` names the folder that the game runs from. Both are in the `rockhero`
folder in the save folder. The installer makes that save folder, `Save`, next to the `Game` folder, and the game uses it when it is there.
Without it, the save folder is `%USERPROFILE%\AppData\LocalLow\YARC\YARG\release` on Windows, with `rockhero` next to it. A game with
`-persistent-data-path X` uses `X` and `X\rockhero` instead, so a test never sees the real account.

Every request also says which computer it is from. That is in `device.json` in the normal `rockhero` folder, for the installer and all copies
of the game together, also for one with `-persistent-data-path`.

The DLL and the installer on the server have to come from the same version of the sync library. An older installer can't read a newer list of
installed files. It then takes all of them for the player's own, and those are never removed.

## Choices

| Choice | Reason |
| --- | --- |
| Download everything first, install later | The library never changes under a menu or a song, and stopping never leaves half an update |
| Installing waits for the Updates page | The player isn't surprised by a loading screen or restart in another menu. The notice says that it is ready |
| A song stops the download, and it starts again in the menus | Nothing uses the network or disk during a song. Finished files and parts of files are kept |
| **Updates** is always in the help bar of the main menu | One place that works with a guitar, also without a notice and for a copy that isn't connected |
| A release from before `boot.config` was written, which every build does, is ignored, unless a sync put that file there | A game that was built on this PC must not go back to an older one. In an installed game the time says nothing |
| The editor never gets a new version of the game | It would be installed in the project folder |
| Signing in is refused when `install.json` names another game that still exists | There is one installation per save folder. The other game would no longer get updates |
| A release or content that is already on the disk is only put on record | After publishing from this folder nothing differs but the name |
| Problems while checking in the background are only in the log | Playing without the server must feel normal |
| On a Mac the installer in the game folder isn't updated along with the game | The server has it as an archive there. Running a newer download replaces it |

The songs on the PC that the content is published from are never changed: the library refuses every folder in
`%USERPROFILE%\.rockhero\protected-folders.json` and every folder with a `.rockhero-source` file. The page then only updates the game.

A picture of an achievement that was replaced by another with the same name only changes after a restart.

## Testing

- The logic has EditMode tests in `Assets/Tests/EditMode/Online`, with a server in memory.
- For the whole thing, run `scripts/test-server.ps1` of the server repository, install a build with the installer and `--data-dir`, and start
  it with [remote control](remote-control.md) and the same data folder: `start.ps1 -Game <exe> -Data <folder> -KeepData`. `updates` in
  `/state` has the step, the notice, the progress and the texts on the page.
- Never put the real Songs folder in the settings of such a copy.
