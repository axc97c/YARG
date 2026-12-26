# Custom characters (`.yargchar`) — authoring and distribution

This page is for people **making** characters. How YARG loads them internally is documented for developers in
[`developer/venue-custom-characters.md`](developer/venue-custom-characters.md); you should not need any of that to export
a character.

---

## 1. What you can make

A `.yargchar` package is **one character prefab**. The game puts it on a band slot and drives it with the animations for
that slot, so a character needs no animations of its own unless you want to supply them:

| Character | Needs | Slots it can fill |
| --- | --- | --- |
| Default-animated | A `VenueCharacter` component (VRM or any skinned rig) | Any slot |
| Custom-animated | `VRMCharacter` with **Use Custom Animations** checked and a genre animation map | Only the slot set in `Type` |

Don't add an instrument to your character unless it is restricted to a specific slot.

---

## 2. Exporting

1. Author the character prefab. The prefab may be the character itself, or a **wrapper prefab that contains it** -
   exactly one `VenueCharacter` must exist somewhere in the hierarchy. Everything outside the character subtree is not
   packaged, and the wrapper's own transform is not either: the packaged root is the character, so author it at the
   origin with an identity rotation and a scale of `1`.
2. Right-click the `VenueCharacter` component and choose **Export Character**, or select the prefab and use
   **YARG ▸ Tools ▸ Export Character**. Then drop the prefab into the window. (The export always works on the prefab
   asset, never on a scene instance.)
3. Fill in `Name`, `Author` and `Description`. The window shows the type and gender that will be written; set those on the
   component. Repeat exports remember the metadata per prefab.
4. Choose where to save. The result is a single `.yargchar` file.

The exporter refuses, with a message rather than a broken package, when:

- there is no `VenueCharacter`, or more than one character in the prefab;
- the character (or its parents) has a non-uniform lossy scale.

### Legacy raw bundle

Checking **Legacy raw bundle** writes the bare AssetBundle that older YARG exported instead of a container. Use it only
to ship a character to a version of the game that predates `.yargchar` metadata: the file still loads everywhere, but the
name, author and gender fields above are dropped.

Each export also builds a macOS (Metal) shader bundle and embeds it so a package works on every platform. That
requires the **MacOS build support module** to be installed in your editor, exactly like venue exports.

### Band, roles and own instruments

The package's `JSON` section can also hold the optional fields below. The export window doesn't ask for them; scripts pass
them to `BackgroundHelper.ExportCharacter`.

| Field | Meaning | When left out |
| --- | --- | --- |
| `band` | The character's band, as the start of its venues' file names: `"GHM"` belongs in `GHM_*.yarground`. Needs `roles`. | No band |
| `roles` | The roles the character suits, such as `["Vocals", "Guitar"]`. In its own band's venues it only takes the first. | `type`, or any role |
| `instruments` | Its own instruments, as files in `Content/instruments`: `{ "Guitar": "kirk.yarginst" }` | The default instrument |

---

## 3. Installing

Drop the `.yargchar` into `Content/characters` next to the `Songs` folder. Without that folder the game uses `custom/characters`
under its persistent data folder, and the same goes for `instruments`.
The character then appears in the character select screen.

That screen sorts characters by `Description`, then by name. Up and down jump by letter, yellow and blue by description, so
characters from one game are easiest to find when they all have the game's name there. Only those near the front are loaded.

A remote character is an Addressable key labelled `character`; it is not installed from a file.
