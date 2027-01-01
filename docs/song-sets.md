# Song sets (main menu "Set" page)

The main menu's Set page and the per-set careers are driven by the folder layout of the
song library, except for [our own sets](#our-own-sets). The code still uses the older "Base Game" name. The library-side guide covers the
folder conventions, `Data\sets` with the career, highlights and artwork of each set, `career.json` fields, the pack career generator and how to add packs, albums,
charters or official games. It lives with the library, at `D:\Projects\RockHero\Tools\LIBRARY.md`.

Code map:

| File | What it does |
|---|---|
| `Assets/Script/BaseGames/BaseGameLibrary.cs` | Discovers sets under the song folder holding `1 Official`: its `Guitar Hero`/`Rock Band`/`Other` game folders, `2 Packs`, the charters in `4 People`, and `3 AutoChart` ("Autocharter") and `6 YARG` as one set each, shown only when the folder exists, and "Albums", which is `5 Albums` and `3 AutoChart` together. Finds [our own sets](#our-own-sets) in `Data\sets`. Also counts songs per set after each scan, builds careers from `career.json` (official games, `2 Packs` and our own sets only) (`unlockPercent`, `allowManualUnlock`, the `venues` of a tier), and saves the selection to `basegames.json` |
| `Assets/Script/BaseGames/BaseGameCatalog.cs` | Pure rules: the `<Game> DLC` attach, charter name merging, unlock criteria, and which venues and characters belong to each official game. Covered by `BaseGameCatalogTests.cs` and `SetAssetsTests.cs` in `Assets/Tests/EditMode` |
| `Assets/Script/BaseGames/SetArtwork.cs` | Which pictures the screens show: the set's or the [standard ones](#standard-artwork), see [Artwork](#artwork). Covered by `SetArtworkTests.cs` |
| `Assets/Script/Menu/BaseGame/BaseGameMenu.cs` | The fixed Set page entries and their separators ("Other" and "Rock Hero" only when they have sets), including the "Custom Content" second tier (Back returns to the first): the pack and charter lists, then Rock Band Network, YARG and Autocharter, which select their set straight away |
| `Assets/Script/Menu/Career/CareerListMenu.cs` | The career list, plus the Set list pages when opened through `OpenSets`. Beside each career it shows how many of its tiers are done, as in the details panel. Tiers rather than songs, to match the panel; bonus tiers don't count |
| `Assets/Script/Menu/Career/CareerMenu.cs` | Hold Blue to unlock a tier, for careers that allow it. Manual unlocks persist through `CareerEvaluation`, which decides [what is open](#what-opens-a-career-tier) |
| `Assets/Script/Menu/MusicLibrary/MusicLibraryMenu.SortFilter.cs` | The Quickplay header total is the selected set's size |
| `Assets/Script/Menu/MusicLibrary/MusicLibraryMenu.cs` | The Quickplay header title is the selected set's name ("Music Library" for Everything and Practice) |

Rock Band Network is custom content in the menus, but stays in `1 Official\Rock Band` on disk: the challenge files hold its
songs by that path, and the tools for challenges, ratings and copied difficulties rely on it. `BaseGameLibrary` takes it out of
the Rock Band list, and "Official Sets" leaves it out through `BaseGame.ExcludedFolder`. Achievements and challenge artwork
still see it as a game, through `BaseGameLibrary.GetGame`.

`1 Official\Other` is for official games outside the two series, such as Band Hero. They work like the other official games, DLC included.
Achievements see their careers as type `Other`, so they count neither for Guitar Hero or Rock Band, nor as a custom pack's.

## Our own sets

A set of our own is a career with songs from anywhere in the library, such as Rock Hero: Grunge. It has no song folder, only a folder in
`Data\sets` whose `career.json` has `"ownSet": true`. The Set page lists them under "Rock Hero".

- Its songs are the ones in its career, bonus tiers included. They stay where they are and still belong to their own sets, so
  achievements and challenges go on seeing the game they come from.
- `ownSet` is what tells it apart from a game or pack whose songs aren't installed. It also makes the `file` of a song relative to the
  folder that holds `1 Official`, instead of to a song folder of the set.
- It is shown with its `careerName`. The folder's name is only for saved progress and the saved selection, so don't change that.
- Songs that aren't in the library are left out, as in every career. For achievements the career isn't finished without them.
- It has the neutral icon, as its songs have different ones.
- Everything else works as for one official game: Quickplay, menu music, career, highlights and [artwork](#artwork). It doesn't limit the
  random venues and characters, as it has none of its own; its tiers can have `venues`, and its songs [their own band](#the-band-of-a-song).
- In code it is a `BaseGame` in `SetCategory.RockHero`, whose `Filter` picks the songs and whose `Folder` is the one in `Data\sets`, which has
  no songs. So use `BaseGameLibrary.ScopePredicate` and not `BaseGameCatalog.IsInScope` to get the songs of any set.
- Achievements see its career as type `Rock Hero`: it counts as a career, but not as a custom pack's.
- `OwnSetsTests.cs` covers all this.

How to add one is in `LIBRARY.md`, "A new set of our own".

## Venues and characters

An official game that is selected, or whose career is played, gets random venues and band members from that game only; the whole
Guitar Hero or Rock Band list gets those of all its games. `BaseGameLibrary.GetAssets` says which ones, and `BackgroundManager`
uses it in `TryLoadRandomGlobalVenueAsync` and `RankCharacters`. A career goes by its own game, whatever set is selected.

- Venues are recognised by the start of their file name (`GH2_`), characters by their description (`Guitar Hero 2`).
- Rock the 80s uses Guitar Hero 2's, and Smash Hits also uses World Tour's characters.
- Rock Band 1, 2 and 3 share venues, which are installed once, under `RB2_` or `RB3_`. `BaseGameCatalog.cs` therefore lists them by
  name: 41 for Rock Band 1, 56 for Rock Band 2, and for Rock Band 3 four `RB2_` ones besides all of `RB3_`.
- There is no limit for Everything, Official Sets, packs, charters and other custom content, our own sets, Tour, and games without anything of
  their own: Band Hero, Guitar Hero Live, On Tour, The Beatles, AC/DC, Blitz and Rock Band 4.
- Only the random choice is limited. A song's own background, the pinned venue, picked characters, the singer a song names and a venue's
  own band come first as always, and random spots in a Lego venue still get Lego characters.
- Lego Rock Band's venues turn up at random only in its own set and career, not in the whole Rock Band list, Tour or anywhere else.
- If nobody from the game suits a spot, by role or the singer's gender, it gets the normal random choice from all games. The same
  goes for the venue if none of the game's venues is installed or all are turned off.
- A new game with assets needs a line in `_assets` in `BaseGameCatalog.cs`.

### The venues of a career tier

A tier in `career.json` can list `venues`, by file name without `_Band` (`"venues": ["GH3_Party", "GH3_Dive"]`), like the tours do.
`BaseGameLibrary.GetTierVenues` gives the list for the tier being played and `BackgroundManager` picks one at random for each
song, not the same twice in a row if there is a choice.

- It comes before the song's own background, the pinned venue and the setting that turns global backgrounds off. Only the venue
  is set: characters are picked as always.
- Names that aren't installed, or that the player turned off, are skipped. If none is left, or the tier has no list, the venue is
  chosen as described above: pinned, or random from the game.
- [original-careers.md](original-careers.md) says which venues the original games use for their tiers, where that is in their
  files, and which lists are our own choice. `CareerVenuesTests.cs` covers the code.

### What opens a career tier

Without a rule, a main tier opens when `unlockPercent` of the songs in the main tiers before it are finished, and a bonus tier is open from
the start. A tier in `career.json` can have one rule of its own in `opens`, as the original games did:

| `opens` | The tier opens | Used by |
|---|---|---|
| `{ "tiers": 3 }` | After three finished tiers, whichever they are. 0 is open from the start | World Tour, Warriors of Rock |
| `{ "stars": 21 }` | At 21 stars in the whole career, or when all main tiers before it are finished | Metallica, Smash Hits, Van Halen, Guitar Hero 5 |
| `{ "after": "17. Times Square" }` | When the tier with that name is finished | The last tier of World Tour and Guitar Hero 5 |

- A tier is finished with all its songs, with any number of stars. In the original games a finished song always had at least three.
- **A bonus tier with `opens` is an optional gig:** it isn't needed to finish the career, but it counts for opening others. Other bonus tiers
  don't count.
- Finishing everything before a tier always opens it, so a star target can only open it sooner. A bonus tier needs the stars.
- The career page shows every locked tier that has a rule, with what opens it. Without rules it shows only the next one.
- A tier that was open stays open, also when its rule changes.
- Versions of the game from before this ignore `opens`: there, bonus tiers are open from the start and main tiers follow each other.
- `CareerUnlockTests.cs` covers this. The numbers of the original games come from their scripts.

**Songs inside a tier** are open together with it, unless they have an `opens` of their own:

| `opens` of a song | It opens | Used by |
|---|---|---|
| `{ "songs": 4 }` | After four finished songs among those before it in the tier | Encores and bosses of most games, opening acts of Aerosmith, venues of Lego |
| `{ "stars": 9 }` | At nine stars in the tier | Guitar Hero 5, Warriors of Rock |
| `{ "careerStars": 31 }` | At 31 stars in the whole career | Encores of Metallica and Smash Hits |

- `"encore": true` hides the title until the song opens, `"boss": true` marks a guitar battle. They don't lock a song by themselves.
- Too few stars never block a tier: when every open song of it is finished, the next one opens.
- A finished song is always open. The career page tells what the song just played has opened.
- `"skipSongOn": "Medium"`, for the whole career: with a song of the tier finished on this difficulty or an easier one, one of its songs
  can be left out, but not an encore or boss. Guitar Hero 1, 3 and Aerosmith do this on Medium, 2 and Rocks the 80s on Easy. The tier
  then opens others, but only counts as finished for achievements with all its songs.
- Orange plays the whole tier as one set (`CareerMenu.PlayTier`). Each song counts by itself, so stopping early loses nothing. Songs
  that still need stars are left out.
- `CareerUnlockTests.cs` covers this too.

**Money** follows from the best result of each song (`cash` in `career.json`, class `CareerCash`): an amount for three, four and five stars
on each difficulty, and optionally for the first, second, ... finished tier. A tier or song with a `price` has to be bought with it.

```json
"cash": { "start": 50, "stars": { "Medium": [150, 200, 250], "Hard": [150, 200, 250] }, "tiers": [100, 200] },
```

- World Tour sells five gigs. Guitar Hero 1, 2, 3 and Aerosmith sell their bonus songs, which stay free outside the career.
- A tier has to meet its own rule first. One that was open before it had a price stays open.
- Prices of songs only count in careers started since they have them (`VERSION_WITH_SONG_PRICES`).
- Only what was bought is saved, as an unlocked tier with the id of `CareerEvaluation.GetPurchaseId`. So it syncs like one.

**The story** of a career is told on cards: text over the picture of its tier, one button to go on. All texts are optional, and a career
without them looks as it did before. Versions of the game before 1.0.4.0 ignore them. The writing rules for our own sets are in
`Content\sets\STORY.md`, next to the repository.

| Field | In | Its card shows |
|---|---|---|
| `story` | The career | Before the story of the first tier, when the career page opens for the first time |
| `story` | A main tier | On the career page, once the tier is open and the main tiers before it are finished. Whoever plays ahead gets it when starting the first song of the tier |
| `story` | A bonus tier | When it opens, or if it is open from the start, with its first song |
| `closing` | A tier | When it is finished, before the messages about what that opened |
| `ending` | The career | After the `closing` of the main tier that was finished last |

- A main tier waits for the ones before it because of `unlockPercent`: at 75%, tiers open long before the one that is played is finished.
- Every card shows by itself once for each save of a career, so once per player or band, and again after a reset. For a `story` that is saved with
  the tier (`CompletionBonusSeen`, a column that had no use before) and synced. A `closing` and the `ending` follow from what the last song finished.
- A tier with a finished song doesn't tell its `story` any more. So when a career gets a story, someone halfway only sees what comes next.
- The Story row under the name of an open tier shows its cards again, as far as they have happened.
- The rules are in `CareerStory.cs`, the card is `DialogManager.ShowStory`. `CareerUnlockTests.cs` covers the rules.

**More careers of a set** are in files next to `career.json`, such as `career.bass.json`. They have the same format, their own progress and:

- `"instruments": ["FiveFretBass"]`: the only ones that can be chosen and that count.
- `"players": 2`: how many have to play at least.
- The set's own song list and achievements only use `career.json`, except for achievements about finishing any career on an instrument.
- Installed: bass and band for World Tour, Metallica, Smash Hits and Van Halen, and co-op for Guitar Hero 3, in the order of the games.

### Which career uses what

Update this when a `career.json` gets other rules. Each row lists every installed career that uses it.

| How main tiers open | Careers |
|---|---|
| One after another, with every song | Guitar Hero 1, 2, 3, Rocks the 80s, Aerosmith, Band Hero, Live and the On Tour games; every Rock Band game but Lego |
| One after another, with 75% of the songs (`unlockPercent`) | Our own sets, Fortnite Festival, Stage Tour and the packs |
| By finished tiers | World Tour, Warriors of Rock |
| By stars | Metallica, Smash Hits, Van Halen, Guitar Hero 5, Lego Rock Band |

| Also | Careers |
|---|---|
| Last tier opens after a certain one | World Tour, Guitar Hero 5 |
| Bonus tiers open after a certain one | Our own sets, Guitar Hero 3 co-op. World Tour's optional gigs open by finished tiers, Metallica's Stone Nightclub by stars; other bonus tiers are open from the start |
| Encores or bosses after a number of songs | Guitar Hero 2, 3, Rocks the 80s, Aerosmith, World Tour, On Tour, Decades, our own sets, Fortnite Festival, Stage Tour, some tiers of Warriors of Rock |
| Venues inside a tier after a number of songs | Lego Rock Band |
| Songs by stars in the tier | Guitar Hero 5, some tiers of Warriors of Rock |
| Encores by stars in the career | Metallica, Smash Hits |
| Boss songs | Guitar Hero 3, Aerosmith, World Tour |
| Leaving out a song | On Medium: Guitar Hero 1, 3, Aerosmith. On Easy: Guitar Hero 2, Rocks the 80s |
| Money for optional gigs | World Tour |
| Money for bonus songs | Guitar Hero 1, 2, 3, Aerosmith |
| Bass and band careers | World Tour, Metallica, Smash Hits, Van Halen |
| Co-op career | Guitar Hero 3 |
| Tours in Tour mode | Rock Band 1, 2, 3, see [tour.md](tour.md) |

In our own sets the encore of a main tier opens after all but one of the songs before it, so that one hard song can't block it.
Band Hero opened its tiers by stars in the real game, but the numbers weren't found.

### The band of a song

A song in the `career.json` of [our own sets](#our-own-sets) can list `characters`, by file name without `.yargchar`
(`"characters": ["GH5_kurtcobain", "GH5_kurtcobain_drummer"]`). They play it in that set's career, and in Quickplay while the set is
selected. Anywhere else the song looks as always. `BaseGameLibrary.GetSongCharacters` gives the list, and `RankCharacters` treats it like
the band of a venue:

- Each takes the spot of the first of their `roles`: Kurt Cobain sings, although he also plays guitar. The other spots get the normal
  choice, and nobody from the list turns up in one of those at random.
- They come before the singer a song names and the venue's own band.
- "Use Band Characters in Band Venues" turns them off, and with "My Characters Override the Band" the player's picks come first.
- Characters that aren't installed or are hidden are skipped.
- `BandChoiceTests.cs` and `OwnSetsTests.cs` cover this.

`/state` of the [remote control](remote-control.md) shows the venue and the characters of the players' instruments.

## Artwork

While an official game or a set of our own is selected, or its career is played, the screens show its pictures. They are in its folder in
`Data\sets`, not in this repository or the build, because those of the games are copyrighted.

| In `Data\sets\<set>\` | Where it shows |
|---|---|
| `loading\*.jpg` | Loading screens, startup and song scans included: a random one each time, never the same twice in a row |
| `background.jpg` | The main menu and the Set pages, for any set (`BaseGameLibrary.GetBackground`) |
| `menu.jpg` | Behind the pages after the main menu, where a page has no background of its own. Not behind the credits |
| `career\*.jpg` | The career page: the first file is the first tier's, and so on. Fewer files than tiers are spread over them |
| `pause.png` | Over the paused song: see-through, with the artwork on the right |
| `results.jpg` | The results, instead of the album cover |

- `.jpg`, `.jpeg` and `.png` all work, in 16:9. They are the plain artwork, with no fades or darkening in them: that is up to the game. It darkens
  them where the text is: the left on the main menu and the pages after it, the top on the results (`BaseGameBackground.SetFade`), and the song list more than
  the sidebar on the career page. The pause menu leaves `pause.png` as it is.
- A missing picture gives the [standard one](#standard-artwork).
- All of Guitar Hero, Rock Band, Other or Rock Hero: loading screens use all its games. The other screens look like one of its games, picked again each
  time Rock Hero starts, from the games with a `menu` picture.
- A career goes by its own game, whatever set is selected.
- `Tools/set-artwork/make_pictures.py` makes all of them (and the main menu's for Rock Band 1 and Stage Tour) from the pictures extracted from the games.
  Which picture goes where is in that script. Rock the 80s has Guitar Hero 2's.
  Lego Rock Band is not in it: it has a set of our own, made by `Tools/set-artwork/sets/finish_lego.py`. The Rock Hero sets
  use `finish_rock_hero.py` there.
- Band Hero, Guitar Hero Live, the three On Tour games, The Beatles, AC/DC, Blitz and Rock Band 4 also have sets of our own, each in its own
  style. Their drawings and prompts are in `sets/<game>` in the content folder, and `Tools/set-artwork/queue/finish.py` sizes
  and installs them (how to run it is in the script). On Tour needs `clean_pixels.py` from
  `Tools/set-artwork/sets` first. The other scripts in `queue` make drawings with the ChatGPT app.
  Blitz keeps its original main menu picture.
- Server: only the owner gets `Data\sets`. If friends ever do, the pictures must stay out.

### Standard artwork

Our own pictures, for every screen whose set has none: Everything, Official Sets, packs, charters, other custom content, and Rock Band Network.
A Tour has them too, whatever set is selected.
They are part of the game, in `Assets/StreamingAssets/artwork`, so everyone gets them.

- The folders are `background`, `menu`, `pause`, `results`, `loading` and `career`, used like the files of a set above.
- `background`, `menu`, `pause` and `results` have one picture for each look: `01` of each belong together, and so on. The game picks a look
  each time it starts. Give all four the same number of pictures, or the looks get mixed up.
- The `career` pictures are spread over the tiers, so that every career goes from the first picture to the last. Only the
  player's own careers with a background keep that.
- Pages about everything, such as Achievements and Tour, have the `background` one. The photo in `Data\sets\1 Official` only shows if there is
  none.
- To add or change pictures, put the drawings in `artwork\raw-photorealistic` in the content folder (`raw` has the older, painted ones) and run `Tools/set-artwork/make_standard_pictures.py`,
  which sizes them. Then build the game.
