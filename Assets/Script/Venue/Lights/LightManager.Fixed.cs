using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using YARG.Core.Chart;
using YARG.Settings;

namespace YARG.Venue
{
    // Venues converted from Guitar Hero and Rock Band have light that the chart does not drive: the light baked into
    // their surfaces, and lamps on the band. Here it follows the lighting cues as well.
    public partial class LightManager
    {
        // What stays of the baked light in the dark, so that the venue does not disappear.
        private const float MIN_BAKED_LEVEL = 0.05f;

        // Name that NeversoftVenueImporter gives the lamps.
        private const string BAND_LIGHT_NAME = "Band Light";

        private static readonly int _bakedScale = Shader.PropertyToID("_BakedScale");
        private static readonly int _lit = Shader.PropertyToID("_Lit");

        // With their original brightness
        private readonly Dictionary<Material, float> _bakedSurfaces = new();
        private readonly Dictionary<Light, float>    _bandLights = new();

        // Those that can cast shadows of the band, the most important ones first. The spotlights on the band are separate,
        // because they are on when the others are off.
        private readonly List<Light> _shadowLights = new();
        private readonly List<Light> _spotlights = new();

        private int  _shadowCount = -1;
        private bool _softShadows;

        // Brightness of the current cue. Always 1 in venues without baked light, whose authors chose their own levels.
        private float _cueLevel = 1f;
        private float _fixedLevel = 1f;

        /// <summary>The light that the crowd of a converted venue gets.</summary>
        public StageLight StageLight
        {
            get
            {
                if (_lightStates == null) return default; // the chart is still loading
                static Color ColorOf(in LightState state) => (state.Color ?? Color.white) * state.Intensity;
                return new StageLight
                {
                    Left = ColorOf(LeftLightState), Center = ColorOf(CenterLightState), Right = ColorOf(RightLightState), Level = BakedLevel
                };
            }
        }

        // Squared, so that the plain baked light drops faster than the lamps and does not wash out their colours.
        private float BakedLevel => Mathf.Max(MIN_BAKED_LEVEL, _fixedLevel * _fixedLevel);

        /// <summary>How bright a cue leaves the venue, from 0 to 1.</summary>
        private static float GetCueLevel(LightingType cue) => cue switch
        {
            // Full brightness is for the big moments only.
            LightingType.BigRockEnding or LightingType.Frenzy or LightingType.FlareFast or LightingType.FlareSlow => 1f,

            LightingType.Chorus => 0.7f,
            LightingType.Verse => 0.4f,

            // These flash the chart's lights. The rest stays low and steady: the whole screen flashing would be too much.
            LightingType.StrobeFast or LightingType.StrobeSlow or LightingType.Stomp => 0.25f,

            LightingType.BlackoutFast or LightingType.BlackoutSlow or LightingType.BlackoutSpotlight or
            LightingType.Silhouettes or LightingType.SilhouettesSpotlight => 0f,

            _ => 0.5f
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

            FindShadowLights(venue);
            UpdateShadows();
        }

        private void FindShadowLights(BundleBackgroundManager venue)
        {
            var cueLights = venue.GetComponentsInChildren<VenueLight>(true);
            _spotlights.AddRange(cueLights.Where(i => i.IsSpotlight).Select(i => i.GetComponent<Light>()));

            foreach (var location in new[] { VenueLightLocation.Back, VenueLightLocation.Left, VenueLightLocation.Right })
            {
                _shadowLights.AddRange(cueLights.Where(i => !i.IsSpotlight && i.Location == location)
                    .Select(i => i.GetComponent<Light>()));
            }

            _shadowLights.AddRange(_bandLights.Keys.OrderBy(i => i.transform.forward.y));
        }

        /// <summary>Applies the shadow settings, which can also change during a song.</summary>
        private void UpdateShadows()
        {
            int count = SettingsManager.Settings.VenueShadows.Value;
            bool soft = SettingsManager.Settings.VenueSoftShadows.Value;
            if (count == _shadowCount && soft == _softShadows)
            {
                return;
            }

            _shadowCount = count;
            _softShadows = soft;
            for (int i = 0; i < _shadowLights.Count; i++)
            {
                SetShadows(_shadowLights[i], i < count, soft);
            }

            foreach (var spotlight in _spotlights)
            {
                SetShadows(spotlight, count > 0, soft);
            }
        }

        private static void SetShadows(Light light, bool on, bool soft)
        {
            light.shadows = !on ? LightShadows.None : soft ? LightShadows.Soft : LightShadows.Hard;
            light.GetUniversalAdditionalLightData().softShadowQuality = SoftShadowQuality.High;
        }

        private void UpdateFixedLights(float deltaTime)
        {
            if (_bakedSurfaces.Count == 0)
            {
                return;
            }

            UpdateShadows();

            _fixedLevel = Mathf.Lerp(_fixedLevel, _cueLevel, deltaTime * (Animation == LightingType.BlackoutSlow ? 5f : 25f));

            float bakedLevel = BakedLevel;
            foreach (var (material, brightness) in _bakedSurfaces)
            {
                material.SetFloat(_bakedScale, brightness * bakedLevel);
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
