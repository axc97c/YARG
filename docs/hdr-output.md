# HDR display output: findings

Status: investigated 2026-12-23, **nothing built**. Everything here comes from reading the project and the URP 17.3 package
source; no HDR build has been tried.

## Summary

The game already renders in HDR internally (linear colour, HDR render targets, bloom), but the picture is reduced to SDR
before it reaches the screen. Sending real HDR to the display is possible, and lighting, neon and note effects would
benefit. Enabling HDR in the project settings is not enough on its own, because of how the layers are combined.

## How a gameplay frame is built today

1. The venue camera renders to `_venueTexture` (`VenueCameraRenderer.cs:136`), with post-processing.
2. The highway camera renders to `HighwaysOutputTexture` (`HighwayCameraRendering.cs:106`), with post-processing.
3. Both textures are `RawImage`s on the main `Canvas` in `Gameplay.unity`, a Screen Space - Overlay canvas. Its children,
   back to front: Background Container, Reference, Venue Output, Highways Output, Tracks View Manager, Main HUD Container,
   Pause Menu Manager, and one prefab.
4. `Camera (No Venue)` is the scene's camera that renders to the screen. Its HDR and post-processing are off.

## What limits it to SDR

| Where | Now | Effect |
| --- | --- | --- |
| `ProjectSettings.asset:160-162` | `allowHDRDisplaySupport: 0`, `useHDRDisplay: 0`, `hdrBitDepth: 0` | No HDR swapchain |
| `High.asset:80`, `Low.asset:80` | Color grading mode is LDR | URP clamps to 0-1 right after tonemapping (`ApplyTonemap` in URP's `PostProcessing/Common.hlsl`) |
| Venue and highway volume profiles | Mostly ACES | Each layer is tonemapped to SDR white in its own texture |
| Overlay canvas | Holds the venue and highway images | With HDR output on, URP draws overlay UI into an `R8G8B8A8_SRGB` texture (`DrawScreenSpaceUIPass.cs:48,59`), which clips at UI white |
| `VenuePP.hlsl:91` | `min(brightened, 1.0)` | The scanline effect clips highlights |

URP only applies its HDR output conversion to a camera that renders to the screen (`isHDROutputActive` requires
`resolveToScreen`), so the venue and highway cameras cannot do it themselves.

Of the 93 venue profiles with a Tonemapping component in this checkout, 81 use ACES, 6 use Neutral and 6 have it disabled.
The highway profile (`Assets/Settings/PostProcessProfile.asset`) uses ACES.

## What is already in place

- Linear colour space, HDR enabled in both URP assets, `DefaultHDR` venue and highway textures.
- Flip-model swapchain is on, and Windows builds currently run on Direct3D 11.
- URP includes HDR tonemapping: Neutral range reduction, or ACES presets for 1000, 2000 and 4000 nits, plus paper white
  and brightness limits.
- Sources brighter than white: fret emission is 11.5x its base colour (`Fret.cs:87,128`), and many venue lights have
  intensities from 10 to over 500.

## Proposed approach

Use the new path only while HDR is on, and leave the SDR path unchanged.

### Step 1: real HDR output

- Turn on HDR display support in the player settings, and switch it at run time from a setting.
- Use HDR color grading, and turn tonemapping off for the venue and highway cameras. Do this at run time so installed
  `.yarground` files do not need re-exporting.
- Move Background Container, Venue Output and Highways Output from the overlay canvas to one drawn by a screen camera with
  HDR and post-processing on. That camera tonemaps once, for the display.
- Leave the HUD, pause menu and other menus on overlay canvases. URP composites them at paper white.
- Settings: HDR on/off, UI brightness (paper white), peak brightness.

### Step 2: effects

- Retune bloom for HDR so highlights stay sharp instead of spreading into haze.
- Remove the scanline clamp, and check posterize, trails and the colour-curve effects with values above 1.

### Step 3: neon and signs

- `NeonLightManager` sets `_Emission_Multiplier` from the light cue intensity. An HDR boost can be applied there. The
  serialized fields must not change, or existing venues break.
- Signs in the converted Guitar Hero venues that are only painted textures need a boost per material.
  `NeversoftVenue.shader` already has `_Glow` for this (line 167), set by `NeversoftVenueImporter.cs:272`. Changing it means
  re-exporting those venues.

## Expected benefit

- **Most:** fret flames, note glow, star power, spotlights, beams, neon.
- **Little or none:** menus, album art, video backgrounds. Their sources are SDR.

## Risks and open questions

- Venue colours will shift, since most were tuned with ACES applied per layer.
- Video and image backgrounds are SDR and would look dull if tonemapped again. They need to bypass it or be compensated.
- The highway is blended over the venue using its alpha. Check edges and fades once both layers hold values above 1.
- The venue fade overlay used by `BackgroundManager` must stay in front of the venue after the move. Its place in the
  hierarchy was not checked.
- HDR shader variants may be stripped from builds. Check in a player build, not only in the editor.
- Desktop screenshots cannot be used to judge the result while Windows HDR is on. Judge it on the monitor.

## Suggested first test

Build step 1 only, and compare HDR on and off in one neon-heavy venue before doing any tuning or re-exporting.
