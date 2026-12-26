# Song sets (main menu "Set" page)

The main menu's Set page and the per-set careers are driven entirely by the folder layout of the
song library. The code still uses the older "Base Game" name. The library-side guide covers the
folder conventions, `Data\sets` with the career, highlights and artwork of each set, `career.json` fields, the pack career generator and how to add packs, albums,
charters or official games. It lives with the library, at `E:\Games\RockHero\LIBRARY.md`.

Code map:

| File | What it does |
|---|---|
| `Assets/Script/BaseGames/BaseGameLibrary.cs` | Discovers sets under the song folder holding `1 Official`: its `Guitar Hero`/`Rock Band` game folders, `2 Packs`, the charters in `4 People`, and `3 AutoChart` ("Autocharter") and `6 YARG` as one set each, shown only when the folder exists; packs and charters are each split by the 80% rule. Also counts songs per set after each scan, builds careers from `career.json` (official games and `2 Packs` only) (`unlockPercent`, `allowManualUnlock`), and saves the selection to `basegames.json` |
| `Assets/Script/BaseGames/BaseGameCatalog.cs` | Pure rules: the `<Game> DLC` attach, charter name merging, the 80% "no expert only" pack split, unlock criteria. Covered by `Assets/Tests/EditMode/BaseGameCatalogTests.cs` |
| `Assets/Script/Menu/BaseGame/BaseGameMenu.cs` | The fixed Set page entries and their separators, including the "Custom Content" second tier (Back returns to the first): the pack and charter lists, then Rock Band Network, YARG and Autocharter, which select their set straight away |
| `Assets/Script/Menu/Career/CareerListMenu.cs` | The career list, plus the Set list pages when opened through `OpenSets`. Beside each career it shows how many of its tiers are done, as in the details panel. Tiers rather than songs, to match the panel; bonus tiers don't count |
| `Assets/Script/Menu/Career/CareerMenu.cs` | Hold Blue to unlock a tier, for careers that allow it. Manual unlocks persist through `CareerEvaluation` |
| `Assets/Script/Menu/MusicLibrary/MusicLibraryMenu.SortFilter.cs` | The Quickplay header total is the selected set's size |
| `Assets/Script/Menu/MusicLibrary/MusicLibraryMenu.cs` | The Quickplay header title is the selected set's name ("Music Library" for Everything and Practice) |

Rock Band Network is custom content in the menus, but stays in `1 Official\Rock Band` on disk: the challenge files hold its
songs by that path, and the tools for challenges, ratings and copied difficulties rely on it. `BaseGameLibrary` takes it out of
the Rock Band list, and "Official Sets" leaves it out through `BaseGame.ExcludedFolder`. Achievements and challenge artwork
still see it as a game, through `BaseGameLibrary.GetGame`.
