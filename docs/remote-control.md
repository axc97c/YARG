# Remote control

Lets a script or a Claude session see, drive and test the running game with local HTTP commands: no desktop control, no focus, and the
game can stay minimised or covered. It only exists when the game is started with `-remote-control <port>`; a normal launch opens no port.
It listens on 127.0.0.1 only, and refuses requests from web pages (any `Origin` header, or a `Host` other than `127.0.0.1:<port>`, so
`localhost` doesn't work either).

## Start and stop

From PowerShell 7, in the repository:

```powershell
Tools\remote-control\start.ps1                     # the development build in E:\Games\Rock Hero Dev\Game
Tools\remote-control\start.ps1 -Game <exe> -Port 8766   # a test build, or a second game at the same time
Tools\remote-control\stop.ps1 -Port 8766
```

`start.ps1` returns when the game is in the menus, after about 20 seconds. It makes a fresh copy of the development save
(`E:\Games\Rock Hero Dev\Save`, not the one you play with) in
`%TEMP%\RockHero-remote-<port>`, sets that copy to silent and 1280x720 windowed, and starts the game minimised.

- **Always go through these scripts.** Without `-persistent-data-path` the game uses the scores, profiles and settings in the `Save` folder next to its own folder, or the user's real ones when there is none.
- **Always finish with `stop.ps1`**, also after a crash. Unity keeps the window mode in the registry, which the normal game shares, and
  `stop.ps1` puts it back.
- The game can take the focus for about half a second while it starts, before it minimises. After that it stays in the background.
- `focused` in `/state` is what Unity reports, and can stay true after a start even though another window is in front.
- Never close a `RockHero.exe` you didn't start: the user may be playing. `stop.ps1` only touches the game on its port.
- The song library is the real one. Don't delete or edit songs through the game.
- `-KeepData` keeps the data of the last run on that port, for example to test what is still there after a restart.
- To change a setting for a test, edit `settings.json` in the copy while the game is closed, then start with `-KeepData`.

## Requests

GET requests take their arguments in the URL, POST requests as a JSON body. Answers are JSON; a refused request has status 400 and an
`error` that says what would work.

```powershell
$game = 'http://127.0.0.1:8765'
Invoke-RestMethod $game/state
Invoke-RestMethod $game/menu -Method Post -Body '{"action": "Green"}'
```

With curl, give every POST a body, even an empty one: `curl -d '' http://127.0.0.1:8765/pause`.

| Request | Arguments | What it does |
| --- | --- | --- |
| `GET /state` | | Scene, menu, selected item, dialog, players, song progress and scores, the venue, its current camera and the players' characters (null for a built-in one), results, unlocked achievements, everyone's scores if they are on screen, updates with the state of the progress sync, frame rate and the last 20 errors |
| `POST /screenshot` | `name` | Saves `remote-control\<name>.png` in the data folder and returns its path. True colours, unlike desktop captures |
| `POST /menu` | `action`, `hold` or `press` | Presses a menu button: Green (confirm), Red (back), Yellow, Blue, Orange, Up, Down, Left, Right, Start, Select, Search and so on. `hold` is seconds; `press` is `down` or `up` for only that half |
| `POST /text` | `text`, `clear`, `submit` | Types into the focused text field. `clear` empties it first, `submit` presses Enter after. The answer has the text of the field, or null for a password |
| `GET /songs` | `q`, `limit` | Finds songs by name or artist, with their hash, instruments and difficulties |
| `POST /players` | `players` | Replaces all players: a list of `{instrument, difficulty, bot}`. Default: one person on Expert guitar |
| `POST /song` | `song`, `artist`, `players`, `speed` | Starts a song by hash or exact name, from any scene |
| `GET /notes` | `player`, `from`, `to` | The notes of the virtual gamepad's player, with the controls that hit them |
| `POST /input` | `events`, `clear` | Queues gameplay input, see below. Returns how many are `queued`, `sent` and `late` |
| `POST /pause`, `/resume`, `/restart` | | For the current song. Resuming takes about 2 seconds, as the game rewinds first |
| `POST /tour` | `action` and more | Plays a Tour without its menus, see below |
| `POST /back` | | Leaves the song or score screen for the menus. Within the menus use Red |
| `POST /quit` | | Closes the game. Use `stop.ps1` instead, which also does this |

Things to know:

- In `/state`, `selected` is the selected button, and `selectedRow` the selected row in long lists such as the music library.
- Changing scene takes a few seconds, and most requests are refused meanwhile. Wait until `/state` has `loading: false`, and for a song
  until `song.started` is true.
- Search: `/menu` with `Search`, then `/text`, then `/text` with `{"submit": true}` to get back to the list.
- `/song` without `players` uses whoever is connected, which is nobody right after a start. With `players` it can't be used during a song: use `/back` first.
- If `/song` is refused because the song lacks an instrument, its `players` are connected all the same.
- A failed song stops at the fail menu. Pressing Green there continues without failing.
- `selected`, `menu` and so on are null when there is nothing to show. The remote catalog errors at startup come from an unreachable YARG
  server and are normal.

## Playing notes

One player can be a person (`"bot": false`), who plays on a virtual gamepad through the normal bindings and scoring. Requests arrive too
late to hit notes live, so send the inputs ahead, timed to the song. An input at a note's `time` hits it dead on, whatever the frame rate.
Timed input supports five-fret guitar, bass and the like, and drums; use bots for the rest.

This hits every note of the song. Shift the times to test early and late hits, or skip some to miss them:

```powershell
$body = @{ song = 'Thank You Boys'; players = @(@{ instrument = 'FiveFretGuitar'; difficulty = 'Hard' }) } | ConvertTo-Json -Depth 5
Invoke-RestMethod $game/song -Method Post -Body $body
do { Start-Sleep 1; $song = (Invoke-RestMethod $game/state).song } until ($song.started)

$notes = Invoke-RestMethod $game/notes
$events = for ($i = 0; $i -lt $notes.Count; $i++) {
    $note = $notes[$i]
    $next = $i + 1 -lt $notes.Count ? $notes[$i + 1].time : [double]::MaxValue
    $end = [Math]::Min($note.time + [Math]::Max($note.length, 0.05), $next - 0.02)
    foreach ($control in $note.controls) {
        @{ time = $note.time - ($note.strum ? 0.01 : 0); control = $control }   # frets go down just before the strum
        @{ time = $end; control = $control; value = 0 }
    }
    if ($note.strum) {
        @{ time = $note.time; control = $note.strum }
        @{ time = [Math]::Min($note.time + 0.03, $next - 0.02); control = $note.strum; value = 0 }
    }
}
Invoke-RestMethod $game/input -Method Post -Body (@{ events = @($events) } | ConvertTo-Json -Depth 5)
```

- An event is `{time, control, value}`, with `value` 0 for a release. Hold controls for more than 5 ms, or the release is delayed.
- `late` counts events that came after their moment, which are played at once. A few are normal after a pause.
- Leaving or restarting the song drops what is still queued, and resets the counts. Practice mode restarts without that: send `clear`.
- Guitar controls: buttonSouth, buttonEast, buttonNorth, buttonWest and leftShoulder are green to orange, dpad/down strums, select
  activates star power, rightStick/x is the whammy bar.

## Tour

`/state` has the current run in `tour` (null without one): phase, stop, gig, health, retries, rerolls, tips, perks, offers, shop, plans
and the last result, and in `tour.song` the live health and objective of the song being played.

`POST /tour` does one step of a run and returns the run after it. Connect a player with `"bot": false` first (`POST /players`).

| `action` | Other arguments | |
| --- | --- | --- |
| `open` | | Reads the tour files and the player's saved run. Needed once, and again after changing the player or files. Lists the tours |
| `start` | `tour`, `difficulty`, and what to force | Starts a run, replacing the current one |
| `takePerk`, `skipPerk`, `swapPerks` | `perk`, `replace` | The free perk |
| `enterStop`, `reroll`, `play` | `set` and `offer`, from 0 | Goes to the songs, and plays one |
| `buy`, `leaveShop` | `item` (Health, Perk, Reroll or Retry), `perk`, `replace` | The shop |
| `retry`, `giveUp` | | After failing a song |

`start` can force `stop`, `perks`, `objective`, `twist`, `venue`, `health`, `retries`, `rerolls` and `tips`. The first four are ids or
numbers as in the files and `/state`, and apply to the stop the run starts at. With `perks`, also an empty list, it skips the choice of
the first perk.

```powershell
$steps = @{ action = 'open' }, @{ action = 'start'; tour = 'garage-days'; difficulty = 'Hard'; perks = @('second-wind'); health = 5 },
    @{ action = 'enterStop' }, @{ action = 'play' }
$steps | ForEach-Object { Invoke-RestMethod $game/tour -Method Post -Body ($_ | ConvertTo-Json) }
```

`/pause`, `/restart` and `/back` work as in the menus: restarting or leaving fails the song. An open Tour page doesn't notice these steps,
so use either the page or these.

To test with other rules, make a folder with `Data\tours` and an empty `Songs` folder in it, and put that `Songs` first in
`SongFolders` in the copy's `settings.json`. The first song folder with a `Data\tours` next to it is used.

## Updates

`updates` in `/state` has the step of the [updates](updates.md) (`None`, `Checking`, `UpToDate`, `Found`, `Downloading`, `Paused`, `Stopped`,
`Downloaded`, `Installing` or `Failed`), the notice on the main menu, the progress, the last error, and the start of the list of what is new.
`page` has the title and text of the Updates page while it is open. Press the buttons with `/menu`: Blue on the main menu opens the page.
When the game has updated itself it answers on the same port again, as another process.

## How it works

The code is in `Assets/Script/Remote`. In this mode the game also doesn't pause, cap its frame rate or dim when it is in the background.
The tests are in `Assets/Tests/EditMode/RemoteControlTests.cs`.
