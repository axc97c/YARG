# Auto difficulty

Models in use: `gh-2026.12.22` and `rb-2026.12.22`.

## Goal

A player picks a difficulty that a song doesn't have for a five-fret part (for example Hard on an
Expert-only custom). The game builds that difficulty from the song's Expert chart when the chart loads,
in Rock Band or Guitar Hero style. The player chooses the style in settings, and can turn the feature off.

Scope of the first version:

- Instruments: five-fret Guitar and Bass. The models were trained on these.
- Rhythm, Co-op and five-lane Keys use the same note format, so the same code can reduce them. They are
  off until someone has playtested them.
- Difficulties: Hard, Medium and Easy, made from Expert. Beginner is then made from the generated Easy as
  strummed wildcards, the way the chart loader makes it from an authored Easy.
- Drums, vocals, pro instruments and six-fret are out of scope.

## Background: the models

The models are trained offline in `D:\Projects\RockHero\Tools\GHReducer\ghreduce.py`, using RiffChart's
chart parsers and feature code. Training reads official charts from the library: 2,480 guitar/bass parts
for GH and 8,397 for RB. Training data and the evaluation set are split by artist. Each style has two
gradient-boosted tree ensembles (scikit-learn `HistGradientBoostingClassifier`):

| Model | Input | Output | Size (RB / GH) |
|---|---|---|---|
| keep | 51 features of one Expert note at one target difficulty | does the note survive (binary) | 300 trees, 37.5k nodes |
| fret | the same 51 features | the note's frets at that difficulty (22 / 23 chord shapes) | 1,650 / 1,725 trees (75 rounds of one tree per shape), 75k / 95k nodes |

Results on held-out official songs, compared with RiffChart's own reducer:

| | RB same notes | RB same frets | GH same notes | GH same frets |
|---|---|---|---|---|
| Hard | 91% (88%) | 89% (88%) | 92% (89%) | 79% (76%) |
| Medium | 87% (80%) | 66% (49%) | 87% (82%) | 64% (39%) |
| Easy | 81% (67%) | 66% (29%) | 82% (77%) | 71% (22%) |

At inference time a tree ensemble is just comparisons and additions. **No GPU, no Python, no ONNX and no
native library is needed.** Everything runs in plain C# on the CPU. The Python code reduces Dream On
(691 Expert notes, all three difficulties) in 30–50 ms with the earlier, smaller fret models. The C# version was
timed on Unity's Mono runtime, outside Unity, with the current ones: 73–82 ms for Dream On, about 100 ms for an
average song, 317 ms for the slowest of 98, and 75–85 ms to load a model. The model files are data shipped with the
game.

## How it works at runtime

1. **Setting.** `Auto Difficulty`, under General > Gameplay: `Off` / `Guitar Hero Style` / `Rock Band Style`. The
   default is Guitar Hero.
2. **Difficulty choice.** `PlayerSelectionRules.HasPlayableDifficulty` also offers the difficulties that
   `AutoDifficulty.WouldGenerate` accepts: the model loaded, the instrument is in scope, and the song has Expert but
   not this difficulty. This uses the scan data the menu already has, so nothing is generated at song select and the
   song cache doesn't change. Generated difficulties are marked "Auto-generated" on the selected difficulty and in
   the selector. With several songs queued, they are marked if any song would use a generated chart.
3. **Chart load.** `GameManager.LoadChart` calls `AutoDifficulty.FillMissing` after `Song.LoadChart()`. It fills in
   every missing or empty Hard, Medium and Easy for both instruments, so a player who changes difficulty mid-song
   gets a generated chart too. Authored difficulties are never replaced.
4. **Play.** The generated `InstrumentDifficulty<GuitarNote>` is an ordinary chart to the engine and the HUD.
5. **Scores.** Saved as normal scores, with nothing to tell them apart from scores on authored charts.
6. **Replays.** See [Replays](#replays).

### Turning it off and failing safely

- `Off` skips generation and the menu change entirely.
- The selected model loads on a background thread at startup and when the setting changes. If the file is missing,
  damaged or unsupported, one error is logged and the menu offers only authored difficulties.
- If generating a difficulty fails, it stays missing. A player who chose it is moved to the nearest difficulty that
  has notes, and a toast says so.

## Components

### 1. Model export (offline, Python): `export_models.py`

`D:\Projects\RockHero\Tools\GHReducer\export_models.py`, next to the trainer. One command per style, run in that
folder:

```powershell
$env:PYTHONPATH = "D:\Projects\RockHero\Tools\RiffChart\src"
D:\Projects\RockHero\Tools\RiffChart\.venv\Scripts\python.exe -W ignore export_models.py rb data\rb\models.pkl rb-2026.12.22
D:\Projects\RockHero\Tools\RiffChart\.venv\Scripts\python.exe -W ignore export_models.py gh data\gh\models.pkl gh-2026.12.22
```

It writes `reduction-<style>.json` and `parity-<style>.json.gz` to `export\`, reads both back, and checks them
with a reference evaluator in plain Python. It exits with an error if a single value differs.

The model file is plain JSON, 3.2 MB for RB and 3.8 MB for GH:

```json
{
  "format": 1,
  "style": "rb",
  "model_version": "rb-2026.12.22",
  "feature_version": 1,
  "feature_names": ["difficulty", "pos48", ...],
  "keep": { "classes": [0, 1], "baseline": [b], "trees": [[tree], [tree], ...] },
  "fret": { "classes": [1, 2, 3, ...], "baseline": [b0, b1, ...], "trees": [[tree per class], ...] }
}
```

`trees[iteration][k]` adds to the score of class `k`. The binary keep model has one score, not two. A tree is
a set of parallel arrays indexed by node. Node 0 is the root.

| Field | Meaning |
|---|---|
| `feature` | index into the 51 features, or -1 for a leaf |
| `value` | leaf: its value. Numeric split: the threshold. Categorical split: 0, unused |
| `left`, `right` | child nodes (0 for a leaf) |
| `categories` | only for categorical splits: `{"<node>": [feature values that go left]}` |

To evaluate one note, for each class:

1. Start from `baseline[k]`.
2. Walk each tree from node 0. A numeric split goes left when `x <= value`. A categorical split goes left when
   `x` is in the node's list. Otherwise go right.
3. Add the leaf's `value`, one tree after the other in the stored order, all in `double`.

The categorical features are 0 (`difficulty`) and 19 (`mask`). Their values are below 64, so C# can load each
list into a `ulong` bit set.

What scikit-learn does internally, and what the export does about it (checked in the 1.9.1 source):

- **Thresholds and leaf values are float64.** The float32 features are widened to float64 before the comparison.
- **Feature order.** With `categorical_features` set, the trees see the categorical columns first: 0, 19, then
  1-18, then 20-50. The export maps the indexes back to the order in the feature table below.
- **Category values.** Each category is replaced by its rank among the values seen in training. The export
  writes the real values instead.
- **Unknown categories** (for example a chord shape that isn't in the training data) go the way missing values
  go at that node. The export works this out for every mask from 0 to 63 and puts it in the lists, so C# needs
  no list of known categories.
- **Missing values** can't occur, because no feature is ever NaN. The missing-value direction isn't exported.
- **The baseline** is added once per class, before any tree. No learning rate is applied when predicting: the
  leaf values already include it.

This reads private attributes (`_predictors`, `_baseline_prediction`, `_preprocessor`), so the script refuses
to run on another scikit-learn version until someone has checked them again.

**Bigger models.** Plain JSON takes about 28 bytes per node. A fret model of 300k nodes would
make a file of roughly 9 MB, which is still workable. If size or load time becomes a problem, store each array
as base64 of little-endian values. Thresholds can also shrink to float32 with no change in results, if each is
rounded **down** to the nearest float32, because the features are float32 as well.

#### Parity fixtures

`parity-<style>.json.gz` is about 13 MB (84 MB unpacked). GH has 48 songs and RB has 50:

- up to 40 `.mid` guitar and bass parts by held-out artists, about half of them with several time signatures
  (GH has only 18 different held-out songs like that);
- 10 Expert-only `.chart` customs, because every official song is a `.mid`. They add resolutions 192, 320 and 500.

Neither set contains a chord of open plus fretted notes, so that case needs a hand-made test.

Each entry of `songs` holds:

| Field | Meaning |
|---|---|
| `source`, `chart_format`, `instrument`, `held_out_official` | where the song comes from |
| `resolution`, `tempos`, `time_signatures`, `downbeats` | tempo map, plus bar starts in ticks |
| `expert` | `tick`, `mask` (RiffChart bits), `sustain`, `type` (0 strum, 1 HOPO, 2 tap), `star_power` as [tick, length], `solos` as [start, end] |
| `features` | `[feature][note]`. Feature 0 is null: it is 0 / 1 / 2 for hard / medium / easy, and no other feature depends on the difficulty |
| `difficulties.<name>` | `keep_raw[note]`, `fret_raw[note][class]`, and the generated `notes` in the same form as `expert` |

**The fixtures contain note data from official charts and this repo is pushed to a public host, so they must never be
committed.** See [Testing](#testing).

### 2. Reducer: `Assets/Script/Song/`

It is in the game and not in `YARG.Core`, which was still the official version then. See [song-streaming.md](song-streaming.md#yargcore) for its own changes.

| Type | Job |
|---|---|
| `TreeEnsemble` | Loads one model from the JSON and computes raw scores. |
| `ReductionFeatures` | The 51 float32 values per Expert note listed in [The 51 features](#the-51-features): a port of RiffChart's `post/reduce.py:features` plus `ghreduce.py:fret_features`. |
| `DifficultyReducer` | Holds the two ensembles of one style and makes one difficulty from Expert. |
| `AutoDifficulty` | Decides what can be generated, loads the models, and adds the generated difficulties to a chart. |

The steps `DifficultyReducer` takes match `ghreduce.reduce` and RiffChart's `_finish`:

1. Compute features for every Expert chord (a parent note plus its `ChildNotes`).
2. Keep the notes where the raw `keep` score is at least 0, which is sklearn's p >= 0.5.
3. For kept notes, pick the highest-scoring `fret` class that is **no harder than the Expert chord**: no more notes
   and no wider fret span. This stops the model inventing split chords that aren't in Expert. An open note counts as
   one note with span 0, and the open bit of a mixed chord isn't counted. The first class wins a tie, and is used if
   none is allowed. Compare **raw** scores: after a softmax, every allowed class can underflow to 0.
4. Note types and sustains:
   - a HOPO stays one only if the chord right before it in Expert survived with a different generated shape;
     otherwise it becomes a strum. Taps stay taps;
   - every note of the new chord gets the longest sustain of the Expert chord.
5. Copy star power phrases that still contain a note, and all solo phrases. Tremolo and trill lanes and range shifts
   are left out, because they don't fit the reduced notes.

Two deliberate differences from Python:

- A sustain ends where one of its own frets is played again. Python lets them overlap, which can't be played in
  YARG's engine.
- Star power phrases of length 0 are kept, because YARG gives them to the note on their tick.

#### Parity: where the port can go wrong

Generated charts only behave like the Python ones if the features match exactly. Known traps:

- **Open note bit.** RiffChart masks are G=1, R=2, Y=4, B=8, O=16, open=32. YARG's `NoteMask` has the same
  fret bits, but open is 64. Convert that bit at both ends.
- **Float32.** Compute every feature in `double`, cast it to `float`, then compare it, widened back to
  `double`, with the `double` thresholds.
- **Tempo.** Don't take note times from `SyncTrack.TickToTime`, for two reasons:
  - for `.mid` files, `TempoChange.MicroSecondsToBpm` divides in float32, so the BPM is slightly off;
  - it multiplies in a different order from RiffChart, which changes the last bits.

  A simulation of YARG's timing on the fixtures changed at least one feature on about a third of the notes, and
  one keep decision per style. Instead, build a small tempo map from `SyncTrack.Tempos`, using the formulas
  under [The 51 features](#the-51-features). For a `.mid`, recover the exact tempo first:
  `bpm = 60e6 / Math.Round(60e6 / bpm)`. The fixtures confirm that this restores every feature. `.chart` BPMs
  are already exact.
- **Downbeats.** `in_bar` needs bar starts. Compute them from `SyncTrack.TimeSignatures`, not from
  `Beatlines`: when a `.mid` has a BEAT track, `Beatlines` holds the charter's own beat lines, which RiffChart
  ignores. The extra "interrupted" time signatures YARG inserts fall on bar starts, so they do no harm.
- **Expert notes as YARG loads them.** The fixtures start from RiffChart's parsed notes. Two things can make
  YARG's Expert differ before the reducer runs:
  - chords whose notes have different sustain lengths: use the longest for `sustain_beats`;
  - tremolo and trill lanes: `GuitarFinalPass` removes the sustains of all but the last lane note, and
    RiffChart doesn't.
- **Ticks.** Features use `tick % resolution` and `tick / resolution`. YARG keeps the file's ticks and
  `SyncTrack.Resolution`; check that `.mid` parsing doesn't rescale them.
- **Song-level features.** Features 26-30 are per-song constants, computed over the whole Expert part.
- **Number parsing.** Unity's Mono runtime misreads 29 of about 245,000 exported values by the last bit, all of them
  leaf values. That changes the last bits of a few raw scores, but no generated note in the fixtures.

#### The 51 features

`T` is the note's tick, `res` the resolution, `beat = T / res` and `t` the note's time in seconds. "Previous" and
"next" are the neighbouring Expert chords. Divisions are in `double` unless marked "integer". "Seconds" and "bars" mark
the features that need the tempo map and the bar starts. The rest need only ticks, masks, sustains and types.

| # | Name | Formula | Needs |
|---|---|---|---|
| 0 | `difficulty` | 0 hard, 1 medium, 2 easy (categorical) | |
| 1 | `pos48` | `(T % res) * 48 / res`, integer: position in the beat in 48ths | |
| 2 | `salience` | from `pos48`, first match: 5 if 0; 4 if divisible by 24; 3 by 12; 2 by 8; 1.5 by 4; 1 by 6; else 0 | |
| 3 | `in_bar` | `(T - tick of the last bar start <= T) / res` | bars |
| 4, 5 | `ioi_prev_beats`, `ioi_next_beats` | beats since the previous chord / until the next, clipped to 0-8; 8 at the ends of the part | |
| 6, 7 | `ioi_prev_s`, `ioi_next_s` | the same in seconds, also clipped to 0-8 and 8 at the ends | seconds |
| 8 | `sec_per_beat` | `sec(T + res) - sec(T)`: spans a tempo change if there is one | seconds |
| 9 | `density_beats` | number of chords with `beat - 1 <= beat' <= beat + 1`, including this one | |
| 10 | `density_s` | number of chords with `t - 2 <= t' <= t + 2`, including this one | seconds |
| 11 | `chord_size` | number of bits in the mask, open included | |
| 12 | `pitch` | mean fret (green 0 to orange 4), or -1 if the open bit is set | |
| 13, 14 | `pitch_from_prev`, `pitch_to_next` | `pitch - previous pitch`, `next pitch - pitch`; 0 at the ends | |
| 15 | `same_as_prev` | 1 if the previous mask is identical, else 0; 0 for the first chord | |
| 16 | `sustain_beats` | longest sustain in the chord / res | |
| 17 | `note_type` | 0 strum, 1 HOPO, 2 tap | |
| 18 | `first_in_beat` | 1 if `floor(beat)` differs from the previous chord's; 1 for the first chord | |
| 19 | `mask` | Expert mask in RiffChart bits (categorical) | |
| 20-25 | `has_green` ... `has_orange`, `has_open` | the six mask bits, 0 or 1 | |
| 26 | `song_nps` | chords / max(last `t` - first `t`, 1); 0 if there is only one chord | seconds |
| 27, 28 | `song_orange_rate`, `song_open_rate` | share of chords with that bit | |
| 29 | `song_chord_rate` | share of chords with `chord_size > 1` | |
| 30 | `song_sec_per_beat` | median of `sec_per_beat` over the chords, before the float32 cast; mean of the middle two for an even count | seconds |
| 31, 32 | `lowest`, `highest` | lowest / highest fret 0-4; -1 for an open note | |
| 33-38 | `mask_prev3`, `mask_prev2`, `mask_prev1`, `mask_next1`, `mask_next2`, `mask_next3` | mask of the chord 3, 2, 1 before and 1, 2, 3 after; 0 past the ends (numeric, not categorical) | |
| 39-42 | `local_lowest_4`, `local_highest_4`, `above_lowest_4`, `below_highest_4` | over this chord and up to 4 on each side: lowest fret (opens count as 9), highest fret (opens count as -1), `lowest - local_lowest`, `local_highest - highest` | |
| 43-46 | the same with `_8` | 8 chords on each side | |
| 47-50 | the same with `_16` | 16 chords on each side | |

Timing, in `double` and in exactly this order of operations:

- `spt[i] = 60 / (bpm[i] * res)`, `start[0] = 0`, `start[i] = start[i-1] + (tick[i] - tick[i-1]) * spt[i-1]`
- `sec(T) = start[i] + (T - tick[i]) * spt[i]`, where `i` is the last tempo with `tick[i] <= T`

Bar starts: from each time signature's tick, step by `res * numerator * 4 / denominator` ticks until the next
time signature, which starts a new bar even in the middle of one. Compute in `double` as `start + j * step`, then
round half to even (`Math.Round`).

This table was checked by writing the features a second time, note by note, from these formulas alone: all 96,537
fixture notes match the trainer's code exactly.

### 3. Replays

Generation is deterministic: the same Expert chart, style and model version always give the same notes. The replay
format can't hold extra data, so when a chart had generated difficulties, the score database's
`AutoDifficultyReplays` table stores the style and model version by replay checksum. Playing a replay, analyzing it
and the score screen use that record, not the current setting.

If the record is missing or names another model version, nothing is generated, and a replay on a generated difficulty
is refused with a message. This happens after a retrain, on another PC, and if `scores.db` is lost. **Every retrained
model needs a new version string**, or old replays would be played on the wrong notes.

## External dependencies

| Dependency | Needed? |
|---|---|
| Python, RiffChart, scikit-learn | Offline only, to retrain or re-export. Not shipped. |
| ONNX Runtime, ML.NET, any native library | No |
| GPU | No |
| JSON parser | Newtonsoft.Json, which the game already uses. |
| Model files | 2 × about 4 MB, in StreamingAssets |

## Testing

- **Committed:** `DifficultyReducerTests` and `AutoDifficultyTests` (EditMode), with made-up models and charts.
- **Fixtures:** the C# code was checked against `parity-*.json.gz` in a separate project, outside the repo. Raw scores
  and features were bit-equal on .NET, and all 157,757 generated notes had the same tick, frets and type. Repeat this
  after changing the features or the reducer.

## After a retrain

1. Run `export_models.py` for each style with a new version string.
2. Copy the two `reduction-*.json` files to `Assets/StreamingAssets/Reduction/`. Leave the parity files where they are.
3. Update the versions and sizes in this document.

## Open questions

- **Song list.** Filters and sets count only authored difficulties. Should they count generated ones?
- **Where the trainer lives.** `ghreduce.py` is in `D:\Projects\RockHero\Tools\GHReducer` and depends on
  RiffChart's source. Moving it into this repo's `Tools/` folder would keep the trainer, the export format
  and the C# reader in one versioned place.
