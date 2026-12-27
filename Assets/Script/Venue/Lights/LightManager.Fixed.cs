using System.Collections.Generic;
using UnityEngine;
using YARG.Core.Chart;

namespace YARG.Venue
{
    // Venues converted from Guitar Hero and Rock Band have light that the chart does not drive: the light baked into
    // their surfaces, and lamps on the band. Here it follows the lighting cues as well.
    public partial class LightManager
    {
        // What stays of the baked light in the dark, so that the venue does not disappear.
        private const float MIN_BAKED_LEVEL = 0.1f;

        // Name that NeversoftVenueImporter gives the lamps.
        private const string BAND_LIGHT_NAME = "Band Light";

        private static readonly int _bakedScale = Shader.PropertyToID("_BakedScale");
        private static readonly int _lit = Shader.PropertyToID("_Lit");

        // With their original brightness
        private readonly Dictionary<Material, float> _bakedSurfaces = new();
        private readonly Dictionary<Light, float>    _bandLights = new();

        // Brightness of the current cue. Always 1 in venues without baked light, whose authors chose their own levels.
        private float _cueLevel = 1f;
        private float _fixedLevel = 1f;

        /// <summary>How bright a cue leaves the venue, from 0 to 1.</summary>
        private static float GetCueLevel(LightingType cue) => cue switch
        {
            LightingType.Chorus or LightingType.BigRockEnding or LightingType.Frenzy or
            LightingType.FlareFast or LightingType.FlareSlow => 1f,

            LightingType.Verse => 0.5f,

            // These flash the chart's lights. The rest stays low and steady: the whole screen flashing would be too much.
            LightingType.StrobeFast or LightingType.StrobeSlow or LightingType.Stomp => 0.25f,

            LightingType.BlackoutFast or LightingType.BlackoutSlow or LightingType.BlackoutSpotlight or
            LightingType.Silhouettes or LightingType.SilhouettesSpotlight => 0f,

            _ => 0.75f
        };

        private void FindFixedLights()
        {
            var venue = GetComponentInParent<BundleBackgroundManager>();
            if (venue == null)
            {
                return;
            }

            foreach (var surface in venue.GetComponentsInChildren<Renderer>(true))
            {
                foreach (var material in surface.sharedMaterials)
                {
                    // Surfaces that are not lit, such as signs and the sky, glow by themselves.
                    if (material != null && material.HasFloat(_bakedScale) && material.GetFloat(_lit) > 0f)
                    {
                        _bakedSurfaces[material] = material.GetFloat(_bakedScale);
                    }
                }
            }

            if (_bakedSurfaces.Count == 0)
            {
                return;
            }

            foreach (var lamp in venue.GetComponentsInChildren<Light>(true))
            {
                if (lamp.name == BAND_LIGHT_NAME)
                {
                    _bandLights[lamp] = lamp.intensity;
                }
            }
        }

        private void UpdateFixedLights(float deltaTime)
        {
            if (_bakedSurfaces.Count == 0)
            {
                return;
            }

            _fixedLevel = Mathf.Lerp(_fixedLevel, _cueLevel, deltaTime * (Animation == LightingType.BlackoutSlow ? 5f : 25f));

            foreach (var (material, brightness) in _bakedSurfaces)
            {
                material.SetFloat(_bakedScale, brightness * Mathf.Max(MIN_BAKED_LEVEL, _fixedLevel));
            }

            foreach (var (lamp, brightness) in _bandLights)
            {
                lamp.intensity = brightness * _fixedLevel;
            }
        }

        /// <summary>Materials are shared, so in the editor they would keep the brightness of the last cue.</summary>
        private void RestoreBakedLight()
        {
            foreach (var (material, brightness) in _bakedSurfaces)
            {
                // The venue may have been unloaded already
                if (material != null)
                {
                    material.SetFloat(_bakedScale, brightness);
                }
            }
        }
    }
}
