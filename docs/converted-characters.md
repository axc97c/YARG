# Characters converted from Guitar Hero and Rock Band

How to take the characters and their instruments out of the original games again and turn them into files for the
character picker. Everything is done by scripts. The game files, models and finished characters are not in this
repository; you need your own copies of the games.

| Prefix | Game | Version |
| --- | --- | --- |
| `GH1` | Guitar Hero | PlayStation 2 |
| `GH2` | Guitar Hero 2 | Xbox 360 |
| `GH3` | Guitar Hero 3 | PlayStation 3 |
| `GHA` | Guitar Hero: Aerosmith | Xbox 360 |
| `WT` | Guitar Hero World Tour | PlayStation 3 |
| `GHM` | Guitar Hero: Metallica | PlayStation 3 |
| `GHSH` | Guitar Hero Smash Hits | PlayStation 3 |
| `GHVH` | Guitar Hero: Van Halen | PlayStation 3 |
| `GH5` | Guitar Hero 5 | PlayStation 3 |
| `WOR` | Guitar Hero: Warriors of Rock | PlayStation 3 |
| `RB1`, `RB2`, `RB3` | Rock Band 1, 2 and 3 | PlayStation 3 |
| `LRB` | Lego Rock Band | PlayStation 3 |
| `GDRB` | Green Day: Rock Band | PlayStation 3 |

---

## 1. Setting up

Do steps 1 and 2 of [Converted venues](converted-venues.md): the same programs, `Tools/venues/paths.json` and the Festival
package. Characters use Festival's material, so without it nothing can be converted. Three things differ for characters:

- World Tour needs `COMPRESSED/PS3/PAK`, `COMPRESSED/PS3/MODELS/CAR` and `PAK/CAS` from the disc as well. `GHWT` in
  `paths.json` has to be the `COMPRESSED/PS3/ZONES` folder next to them; the folder itself may be missing.
- Rock Band 1 is not in `paths.json`. The Rock Band scripts look for the games in the folders at the top of
  `Tools/rock-band-venues/ark.py`; the environment variables `RB1_DIR`, `RB2_DIR` and so on point them elsewhere.
- Blender is not needed.

## 2. Converting

Unity has to be closed. One batch takes two commands, one for the games and one for Unity:

```powershell
python Tools/characters/extract_characters.py 'GH5_*'
python Tools/characters/convert_characters.py 'GH5_*'
```

Finished characters (`.yargchar`) are in `characters` and instruments (`.yarginst`) in `instruments`, both in the `content` folder
of `paths.json`. `characters/shots` has a picture of each character from the front and the side. Unity needs about four seconds for each.

The batches as they were made:

| Batch | Names |
| --- | --- |
| Guitar Hero 3 and Aerosmith | `'GH3_*' 'GHA_*'` |
| Green Day, Rock Band, Guitar Hero 1 and 2 | `'GDRB_*' 'RB*' 'GH1_*' 'GH2_*'` |
| Lego Rock Band | `'LRB_*'` |
| World Tour to Warriors of Rock | `'WT_*' 'GHM_*' 'GHSH_*' 'GHVH_*' 'GH5_*' 'WOR_*'` |

Warriors of Rock simulates hair, skirts, coats and wings as cloth, in `.clt` files next to the models. `extract_models.py` turns that into
bones, one for about every 6 cm of cloth (`CLOTH_SPACING`), which `HairPhysics` in the game then moves like the hair of the other games.

Without any names, everything is done. The instruments of the chosen characters come along by themselves. Models that were
extracted before are kept, so delete a model to have it extracted again.

## 3. Installing

Copy the `.yargchar` files to `Content/characters` and the `.yarginst` files to `Content/instruments`, next to the `Songs`
folder. [Character packages](character-packages.md) describes the files and that folder.

**Lego characters** turn up at random only in Lego venues (files that start with `LRB_`), where random spots are filled
with them alone, unless none suits the spot. There are so many that they would crowd out everybody else in other venues.
Picked by hand, they play anywhere. The game knows them by their description, `Lego Rock Band`, so keep that heading in the
list. When you install them on another PC, update the game first.

**On a Mac**, characters and instruments also need `mac_shaders.bytes` in `Content/characters`, or they are pink. This one
file does for all of them, because they all use the same two materials. Make it again only when Festival's shader, those
materials or Unity's version change, with Unity closed:

```powershell
& "C:\Program Files\Unity\Hub\Editor\6000.3.5f2\Editor\Unity.exe" -batchmode -projectPath C:\YARG -executeMethod YARG.Editor.GuitarHeroModelImporter.BuildMacShaders -out C:\Out\mac_shaders.bytes -logFile shaders.log | Out-Null
```

## 4. The list

`Tools/characters/characters.txt` has a line for each character and instrument. Its fields, with semicolons in between:

1. **Model**: the prefix of the game and the character's name in it.
2. **Name to show**. The part in brackets is the outfit. Characters whose names are the same up to the bracket are one
   person, who does not turn up twice in a band.
3. **`Male`, `Female`, `Guitar` or `Bass`**.
4. **Band**: the start of the names of the venues in which the character belongs to the band, such as `GHM`, or
   `GDRB_TheWarehouse` for an outfit that goes with one venue. Empty for everybody else.
5. **Roles**: what the character can play. In their own band's venues only the first one counts.
6. **Own instruments**, by their models.

The headings in square brackets are the names of the games, which the picker shows.

To add a character, look up the name in the game, add a line, and run the two commands with that name:

```powershell
python Tools/neversoft-characters/extract_models.py <DATA folder> characters
python Tools/harmonix-venues/extract_milo_models.py <folder with main.hdr> list
python Tools/rock-band-venues/export_character.py RB3 list
```

The first is for World Tour to Warriors of Rock. With `list` instead of `characters` it also reads Guitar Hero 3 and
Aerosmith.

## 5. What was left out

- **The same model twice**, also across games. Other outfits and hair are kept, other colours of the same clothes are not.
- **Crowds, debug figures, drum kits and microphone stands.**
- **Ghosts** in Warriors of Rock: see-through copies of the warriors.
- **Pandora's purple dress** in World Tour, Smash Hits and Van Halen: part of her legs is missing.
- **Loose instruments that no character plays.**

## 6. How it works

| Step | Script | Result |
| --- | --- | --- |
| Read the game | `extract_characters.py`, which runs the scripts for the game | `.glb` models in `characters/NeversoftCharacters` and `characters/HarmonixCharacters` |
| Make the packages | `convert_characters.py` with `Assets/Editor/GuitarHeroModelImporter.cs` | `characters` and `instruments` |

The importer maps the bones to Unity's humanoid skeleton, whatever the game calls them, puts the model in a T-pose, and takes
away props that belong to the venue, such as a microphone or a stool. The game does the rest: animations, holding the
instrument, and moving the drumsticks of the venue's drummer to the new one.

### Faces and moves

Faces and moves are not in the packages. The game has them in `Assets/Resources/Band`, for all characters together:

- `faces.json` has the shapes for singing, blinking and moods. `FaceAnimator` moves the face bones with them. Characters of
  Guitar Hero 1, most of Guitar Hero 2 and Lego Rock Band have no such bones, so their faces stay still.
- `Moves` has captured performances of guitarists and singers from Warriors of Rock, Metallica and Van Halen. `BandShow` chooses
  them by the song's style, tempo and sections, and `BodyMoves` plays them on any character. Some artists have moves of their
  own: see the last column of `Tools/band/moves.txt`. Drummers only have
  some for long breaks, counting in and after the song. The `Win` and `Lose` rows are for the end: `GameManager` waits for the band
  before it shows the score or the fail menu. Where a row has two names, the second is a woman's version of the move.
  In some songs the singer has a microphone stand (`SingAtStand`), and James Hetfield plays guitar while he sings
  (`SingWithGuitar`).

Git ignores that folder, because this repository is public. Copy `Band` and `Band.meta` from `D:\Projects\RockHero\Content\band` to
`Assets/Resources` before you build from a new clone (`Tools\new-worktree.ps1` does it), and put changes there too. To make the
files again, with the `DATA` folders of the three games:

```powershell
blender -b --factory-startup -P Tools/band/faces.py -- D:\Projects\RockHero\Content\band\neversoft-faces.json Assets/Resources/Band
python Tools/band/moves.py E:\Temp\band-moves <Warriors of Rock> <Metallica> <Van Halen>
Unity.exe -batchmode -projectPath . -executeMethod YARG.Editor.BandMovesBuilder.Build -poses E:\Temp\band-moves -model D:\Projects\RockHero\Content\characters\WOR_axel_1.yargchar
Unity.exe -batchmode -projectPath . -executeMethod YARG.Editor.BandMovesBuilder.Build -poses E:\Temp\band-moves\women -women -model D:\Projects\RockHero\Content\characters\WOR_judy_1.yargchar
```

The list of moves and the fitted face shapes for Guitar Hero characters come from
[GXNova Launcher](https://github.com/ElGuslml/GHWoR-Ultimate-Edition), whose MIT licence is in
`Assets/StreamingAssets/GXNova-License.txt`.

## 7. When something goes wrong

- **`MISSING` after extracting**: the name in `characters.txt` is not the game's.
- **`FAILED` after converting**: search `characters/import.log` for the name.
- **The character has no texture or stands crooked**: open the `.glb` in Blender. If it is right there, the fault is in the
  importer, otherwise in the extractor.
