# Progress sync and everyone's scores

Progress follows a player between copies of the game, and everyone with an account sees everyone's scores. Both use the account of
[Updates](updates.md): one name and key per person. Nothing has to be switched on.

## For the player

- **What follows you:** scores, careers, challenges, tours, achievements, and your profile the first time. Not replays, settings, playlists,
  calibration or controllers.
- **When:** a few seconds after the game starts, when you come back to the menus after a song, and every five minutes there. Never during a
  song, and not while the Tour page is open. The Updates page says when it last worked.
- **Without a connection** everything works as normal, and the next connection catches up. Everyone's scores stay visible as they last were.
- **A new PC:** sign in under Updates. Your profile appears by itself, with your progress. If you already made one with the same name there, the
  two become one.
- **Everyone's scores:** the song list shows everyone's best on the selected song, for the instrument you play. The score screen shows your place.

## Rules for merging

Nothing is ever lost: what one copy has and the other doesn't is added, and of two results for the same thing the best stays.

| | Two copies that both changed |
|---|---|
| **Scores** | All of them. The same play is recognised by its moment and song, so a copied save folder gives no doubles |
| **Careers** | Songs and tiers of both together. Starting a career again counts on every copy; songs that the other copy played without knowing move along to the new one |
| **Challenges** | Attempts and runs of both together. A completed challenge stays completed, with the earliest date. Songs passed on two copies can complete one together. With two runs, the one played last counts; when a challenge allows only one and that is lost, the other can still be finished |
| **Tour, runs that ended** | All of them, with the fans they gave |
| **Tour, two different runs going** | Both stay. The one started last is on the Tour page, and the other comes back when that one ends |
| **Tour, the same run continued on two copies** | One has to go: the one with more gigs stays. With as many, one that ended stays, then the one with more tips. So giving up on one copy doesn't end a run that went further on the other; the fans it gave are then paid when that one ends |
| **Tour goals** | The most steps reached. Upgrades: the last choice, and after a conflict the one with the most points in use |
| **Achievements** | Unlocked on either copy is unlocked on both, with the earliest date |

**Achievements that come in with a sync** aren't announced one by one. One message says how many there are, and the page shows them as
unlocked. What you unlock yourself is announced as always.

## A song that gets a new chart

Everything here belongs to a song by the hash of its chart, so a changed chart would start again without scores and as not finished in
careers. A new version of a chart therefore has `original_chart` in the metadata of its `.sng` (or in `song.ini`): the hash of the first
chart, as 40 hex digits. The game then uses that as the song's hash, also for playlists and everyone's scores. Games before 1.0.2.0 don't know the field.

Use it only when the old scores are still fair, so when the charted instruments stayed the same.

## How it works

**Items.** Progress is a set of items with a key and a JSON body, such as one play, one career, or one tour run. The server gives every
change a number that only goes up. It doesn't know the rules: it stores an item only if the game has seen the version before it, and otherwise
gives back what it has. The game merges and sends it again. So all rules are in one place, `ProgressRules.cs`.

| Key | One for each |
|---|---|
| `player/<id>` | Profile with progress. Kept as it was the first time |
| `play/<moment>-<song>`, `play/<session>` | Song that was played: the score, everyone's results, and what achievements remember of it. The second kind is for failed songs and Tour, which save no score |
| `career/<career>/<players>/<number>` | Save of a career; the number goes up when it is started again |
| `challenge/<player>/<challenge>` | Challenge of a player: runs, attempts and completion |
| `tour/<player>/<moment>-<tour>` | Run |
| `tourprofile/<player>` | Goals and upgrades |
| `unlock/<achievement>/<step>` | Step that was reached |
| `event/<name>/<moment>` | Thing achievements remember from outside a song |

**One sync:** get everything after the last number, merge it into the score database, then send what is new or changed. It works in small
steps, and one that is cut short does no harm: the next one repeats what wasn't finished. What changed is found by comparing a hash of each item with that of the last sync, so the rest of the game doesn't need to know
about syncing.

**Speed.** The network is used in the background. Reading and writing the database happens in the menus. A song that starts cancels a sync; it
starts again afterwards.

**Players.** An id is the same on all copies. When a copy has its own profile with the same name, it keeps its id there, and the database
remembers which one it stands for.

**Another account.** A copy's progress belongs to the account that it first synced with. With another account it stops, says so on the
Updates page, and asks before it adds the progress to that account.

**Newer formats.** Items have a format number. An older game that meets a newer one stops syncing until it is updated, so it can't damage it.

**Everyone's scores** come as one list for all songs, only when it has changed, and are kept in the save folder (`scores/everyone.json`). That
way scrolling through songs never waits for the network.

| Part | Where |
|---|---|
| Items, rules, the sync itself, everyone's scores. No Unity code | `Assets/Script/Online/Progress` |
| Reading and writing the score database | `Assets/Script/Scores/Sync` |
| When to sync | `Assets/Script/Menu/Updates/GameProgress.cs` |
| The server's address and key | `ServerConnection`, as for updates |
| Requests | `ServerClient` in the library of the server repository. API: `docs/api.md` there |

## Choices

Made on 2026-12-24 without asking, because the user was away. All can be changed.

| Choice | Why |
|---|---|
| Plays are synced one by one, although the history wasn't asked for | Best scores, play counts, achievements and careers all follow from them, so nothing can disagree |
| Everyone's scores are per account, not per profile. A guest's score on your PC counts as yours | One key per person was decided |
| A place is by points, on your instrument, whatever the difficulty | Points are higher on higher difficulties, so it needs no further rules. The difficulty is shown |
| Scores with bots don't count for everyone's scores | They don't count for your own by default either |
| Two profiles with different names stay two, also when there is only one on each copy | Joining can't be undone |
| Times are those of the clock where it was played | The game saves no time zone |
| Fans for finishing a tour the first time count twice when it was finished on two copies before they synced | Taking them back could lock a tour that was open |
| Removing a person on the website removes their progress there. Their own copies still have it, and send it again after a new invite | Otherwise someone who left stays on everyone's lists |
| A person who forgot the password gets a link for a new one, and keeps everything | Removing and inviting again was the only way |
