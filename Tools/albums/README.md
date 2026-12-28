# Album files for Album Mode

Album Mode and the "Your Albums" playlists read one JSON file per album from
`D:\Projects\RockHero\Data\albums\` (the first one that is next to a song folder). The game reloads
them on every song scan. These scripts generate those files from the song library. Their state lives in
`D:\Projects\RockHero\Data\albums\_analysis` (not in the repo): `candidates.json` (every group seen, with its id),
`verdicts_merged.json` (the classifications) and `mb_results.json` (tracklist lookups). Keep these three:
they let a later run classify and look up only new groups. Everything else there is per-run scratch
(`candidates_current.json`, batches, `new_ids.json`) and can be deleted after a build.

## What the game lists

`AlbumContainer.IsListable`: an album shows when its real tracks (not full-album or medley charts) found in
the library are at least 5 and at least 80% of the official total, or at least 8 when the total is unknown
(`"TotalTracks": null`, shown as `(X/??)`). Album Mode applies the same rule again after filters and sets.

## Album file format

```json
{"Artist": "Oasis", "Album": "Dig Out Your Soul", "Year": "2008", "TotalTracks": 11,
 "Folder": "5 Albums/Oasis - Dig Out Your Soul (2008)", "Generated": true,
 "Tracks": [{"Number": 1, "Title": "Bag It Up", "Artist": "Oasis", "Extra": false}]}
```

Songs match by artist, title and album tag: a chart tagged with another album is not used.
`Folder` (optional) picks between sources that are otherwise equal. Files marked
`"Generated": true` are replaced on each build; hand-written files without it are never touched.

## Adding albums

**Curated album** (simplest): put the charts in `Z:\Games\RockHero\Songs\5 Albums\Artist - Album (Year)\` named
`NN - Artist - Title.sng`, then run step 4 and rescan songs in the game. A folder with under 80% of the album isn't used
for its track list: the album is then built like the others, from every chart of it in the library.

**Albums elsewhere in the library** (run from `D:\Projects\RockHero\Data\albums\_analysis`, Python is `py -3`):

1. Scan: `py -3 D:\Projects\RockHero\Game\Tools\albums\scan_albums.py Z:\Games\RockHero\Songs candidates_current.json`.
   It groups songs by artist + album tag and keeps groups of 5+ distinct songs.
2. Classify new groups. A group is new when its artist + album (case-insensitive) is not in
   `candidates.json`. For each new group:
   - append it to `candidates.json` with the next free `id` (ids key every other file);
   - decide, from music knowledge, whether it is a real album and write a verdict into
     `verdicts_merged.json` under that id:
     `{"id", "is_album", "kind", "total_tracks" (null if unsure), "positions": {"owned title": track no},
     "not_on_album": ["owned titles that aren't album tracks"], "confidence": "high|medium|low", "note"}`.
   With many new groups, split them into batches (`batches/batch_N.json`, ~90 groups each), have parallel
   subagents write `verdicts/batch_N.json` (a list of verdicts, one per id, in input order), then merge.
3. Look up totals: put the new ids (or any to re-check) in a JSON array, e.g. `new_ids.json`, then
   `py -3 D:\Projects\RockHero\Game\Tools\albums\tracklist_lookup.py candidates.json new_ids.json mb_results.json`.
   Deezer first, iTunes if Deezer has nothing; ~1 s per album. Entries that failed or matched nothing are
   retried on the next run. (`musicbrainz_lookup.py` writes the same format but MusicBrainz is very slow.)
4. Build: `py -3 D:\Projects\RockHero\Game\Tools\albums\build_album_files.py`. Writes the album files and
   `album_build_report.md` (every album with found/total, source and flags). If the game is scanning, a
   file can be locked: re-run.
5. In the game, rescan songs.

**An album that gained tracks**, such as one just autocharted: scan as in step 1, replace its entry in
`candidates.json` with the new one (keep the `id`), delete that id from `mb_results.json`, then do steps 3 to 5.
Autocharts match without a "(2022 Remaster)" suffix in their title, both here and in the game.

## How totals are chosen

The lookup picks the edition you own most of (owned tracks minus missing tracks, then the shorter one), so
a fully owned original beats a remaster or deluxe edition. The build then takes the smallest candidate
total (the lookup's, plus the verdict's when it is high confidence or there is no lookup) that is at least
the owned real tracks less 3 bonus tracks; if none fits, the total is unknown. Re-charts of one track under
variant titles ("Devils Island", "... (cover)", "(RB3 version)") count once, but titles whose bracket names
a part, reprise, prelude or number stay separate, and so do an autocharted album's own tracks ("In The Flesh?" and
"In The Flesh"). Songs a tracklist didn't match keep the verdict's
position, then the chart's own track number, then go last.

## Which chart each track uses

`AlbumContainer.PickCharts` looks at the album as a whole. A source is one official game, pack, charter, album
folder or YARG pack; everything in `3 AutoChart` is one source.

1. When the official games have every track between them, they are used.
2. Otherwise, a single source with every track supplies the whole album: a pack, charter or album folder before
   autochart. "Every track" means every one the library has, not the official total.
3. Otherwise the tracks are mixed: official first, then packs, charters, albums and YARG, then autochart. Within
   each, the source with the most of the album goes first, then the one with more guitar difficulties, then `Folder`.

Rock Band Network counts as a pack, although its folder is under `1 Official`. A set on the Set page only shows the
tracks whose picked chart is in that set, so an album can be missing from a set that has other charts of it.
