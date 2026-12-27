# Venues converted from Guitar Hero and Rock Band

How to make the 180 converted venues again from the original games. Everything is done by scripts: no venue was adjusted
by hand in Unity. The game files and the finished venues are not in this repository; you need your own copies of the games.

| Prefix | Game | Version | Venues |
| --- | --- | --- | --- |
| `GH1` | Guitar Hero | PlayStation 2 | 6 |
| `GH2` | Guitar Hero 2 | Xbox 360 | 8 |
| `GH3` | Guitar Hero 3 | PlayStation 3 | 8 |
| `GHA` | Guitar Hero: Aerosmith | Xbox 360 | 6 |
| `GHWT` | Guitar Hero World Tour | PlayStation 3 | 16 |
| `GHM` | Guitar Hero: Metallica | PlayStation 3 | 10 |
| `GHSH` | Guitar Hero Smash Hits | PlayStation 3 | 8 |
| `GHVH` | Guitar Hero: Van Halen | PlayStation 3 | 9 |
| `GH5` | Guitar Hero 5 | PlayStation 3 | 13 |
| `WOR` | Guitar Hero: Warriors of Rock | PlayStation 3 | 10 |
| `RB2` | Rock Band 2 | PlayStation 3 | 25 |
| `RB3` | Rock Band 3 | PlayStation 3 | 33 |
| `LRB` | Lego Rock Band | PlayStation 3 | 25 |
| `GDRB` | Green Day: Rock Band | PlayStation 3 | 3 |

Rock Band 1 is missing because Rock Band 2 has all of its venues. The converters read these versions only; the same game
for another console stores its files differently.

---

## 1. What you need

- **Windows**, with the YARG project set up so that it opens in Unity. `ProjectSettings/ProjectVersion.txt` has the version.
- **Blender**. 5.3 was used.
- **Python 3** with `numpy`.
- **The games**, unpacked to folders. You only need those whose venues you want, plus Guitar Hero 5 for any Guitar Hero
  game from 3 on, Aerosmith included: the crowds of all of them move with its animations.
- **AXL's Festival venue**, as `Festival.unitypackage`. It is somebody else's work and not in this repository. The band,
  the standard cameras and the stage lights of every converted venue come from it.
- **Disk space**: about 150 MB per venue while converting.

## 2. Setting up

1. Copy `Tools/venues/paths.example.json` to `Tools/venues/paths.json` and fill in where Blender, Unity and the games are.
   `content` is the folder for everything that is made. Keep it outside the repository; the `venues` folders below are in there.
   Take out the games you do not have. The example shows which folder of each game is meant.
2. Close Unity and import Festival, with your own paths:

   ```powershell
   & "C:\Program Files\Unity\Hub\Editor\6000.3.5f2\Editor\Unity.exe" -batchmode -quit -projectPath C:\YARG -importPackage C:\Downloads\Festival.unitypackage -logFile import.log | Out-Null
   ```

3. The package also holds older versions of files that this repository already has. Put those back. This undoes every
   change under `Assets` that you have not committed:

   ```powershell
   git restore Assets
   ```

What remains of the package, and the scenes made later, are new files under `Assets/Authoring` and `Assets/Samples`. Do
not commit them. To keep them out of `git status`, list them in `.git/info/exclude`.

## 3. Converting

Unity has to be closed. Start with one venue:

```powershell
python Tools/venues/convert_venues.py all GH2_Small1
```

The finished file is `venues/built/GH2_Small1_Band.yarground` in the `content` folder. [Custom venues](venue-packages.md#3-installing) says where the
game looks for it.
`venues/built/shots` has pictures from all its cameras.

Names may have wildcards (`GH2_*`), and without any name all 180 venues are done. `Tools/venues/venues.txt` has the list.
The two halves can also be run on their own, `export` for the game files and `build` for Unity. Unity needs about a minute
per venue, so all of them take around three hours.

## 4. What happens

| Step | Script | Result |
| --- | --- | --- |
| Draw the crowd | `render_crowd.py`, `render_milo_crowd.py`, `render_milo_crowd_gh1.py`, `crowd_sheet.py` | `venues/crowds` |
| Read the venue | `export_zone.py`, `export_milo.py`, `export_milo_gh1.py`, `export_venue.py` | `venues/ports/<name>` |
| Make a scene | `Assets/Editor/NeversoftVenueImporter.cs` | `Assets/Authoring/Venue/NeversoftPorts/<name>` |
| Add band, cameras and lights, fitted to the venue, and export | `Assets/Editor/VenuePilotBuilder*.cs` | `venues/built` |

The converters are in `Tools/neversoft-venues` (Guitar Hero 3 on), `Tools/harmonix-venues` (Guitar Hero 1 and 2) and
`Tools/rock-band-venues`. Improve a venue by changing the scripts, not its scene: the next run makes the scene anew.

### What the game does with them

The crowd in the venue file is flat and has a short loop. The game shows that only with **Crowd** set to Simple, in Low Quality Mode and
in the venues of Lego Rock Band. Otherwise it puts people of its own where the cards stand, so another crowd doesn't need the venues to be
converted again. The code is in `Assets/Script/Venue/Crowd`, and the people and their moves are in `Assets/Resources/Crowd`. Git ignores that folder, because this repository is public.
Without it the live crowd fails to load, so copy `Crowd` and `Crowd.meta` from `D:\Projects\RockHero\Content\crowd` to `Assets/Resources`
before you build from a new clone (`Tools\new-worktree.ps1` does it), and put changes there too. To make the files again:

```powershell
blender -b --factory-startup -P Tools/rock-band-venues/crowd_people.py -- Assets/Resources/Crowd
```

The shaders in a venue file are not used either: the game replaces them with its own from `Assets/Art/Shaders/VenueShaders`.

The game dims the baked light and the band's lamps along with the song's lighting cues while it plays. How bright each cue is, is in
`Assets/Script/Venue/Lights/LightManager.Fixed.cs`, so changing that does not need the venues to be converted again.
That file also picks the lights that cast shadows of the band, as many as the Band Shadows setting allows. Low Quality has no shadows.

`LightManager.Haze.cs` adds haze in the air and the low fog of the chart's fog cues, as the Haze setting allows; Low Quality has none. Its shader needs the depth of everything it should lie behind, so shaders for venue surfaces need a `DepthNormals` pass. `LightManager.Pyro.cs` adds flames and their light to the pyro.

## 5. When something goes wrong

- **`FAILED` while exporting**: the message names a log in `venues/logs`. Mostly the folder in `paths.json` is wrong.
- **`FAILED` while building**: see `venues/built/build_report.txt`, then `build.log` next to it.
- **`Shader error in 'Shader Graphs/CustomSurface'`** in the logs: comes from the Festival package and does no harm.
- **A build was stopped halfway**: it can leave files in `Assets` that make the next build of that venue fail. Look for new
  files there with `git status` and delete them.
- **The crowd did not change** after editing a crowd script: crowd pictures are kept, so delete them from `venues/crowds`.

The result looks the same each time but is not the same file byte for byte.
