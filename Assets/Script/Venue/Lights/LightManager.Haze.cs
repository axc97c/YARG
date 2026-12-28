using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using YARG.Settings;
using YARG.Venue.Characters;
using YARG.Venue.Stage;

namespace YARG.Venue
{
    // Haze in the air of converted venues that glows in the colours of the stage lights, and low fog over the stage
    // while the chart's fog machine is on. The shaders are VenueHaze and NeversoftBeam.
    public partial class LightManager
    {
        // The same as in VenueHaze.shader
        private const int MOST_HAZE_LIGHTS = 16;

        private const int LAST_OPAQUE_QUEUE = (int) RenderQueue.GeometryLast;

        // The same as in VenueHaze.shader
        private const int HAZE_QUEUE = (int) RenderQueue.Transparent + 50;

        private static readonly int _zWrite = Shader.PropertyToID("_ZWrite");

        private static readonly int _venueHaze = Shader.PropertyToID("_VenueHaze");
        private static readonly int _hazeLights = Shader.PropertyToID("_HazeLights");
        private static readonly int _hazeDirections = Shader.PropertyToID("_HazeDirections");
        private static readonly int _hazeColors = Shader.PropertyToID("_HazeColors");
        private static readonly int _hazeLightCount = Shader.PropertyToID("_HazeLightCount");
        private static readonly int _hazeStage = Shader.PropertyToID("_HazeStage");
        private static readonly int _hazeStageLight = Shader.PropertyToID("_HazeStageLight");
        private static readonly int _stageFog = Shader.PropertyToID("_StageFog");

        private MeshRenderer _haze;
        private Light[]      _hazeSources;
        private Vector4[]    _hazeGlow; // colour times brightness of each source
        private Camera[]     _hazeCameras;
        private Vector3      _bandMiddle; // between their feet
        private float        _hazeLevel;
        private float        _fogLevel;

        private readonly Vector4[] _hazePositionValues = new Vector4[MOST_HAZE_LIGHTS];
        private readonly Vector4[] _hazeDirectionValues = new Vector4[MOST_HAZE_LIGHTS];
        private readonly Vector4[] _hazeColorValues = new Vector4[MOST_HAZE_LIGHTS];

        // The fog that the venue brings itself. It only shows while there is no haze.
        private Renderer[] _oldFog;

        private static float GetHazeLevel()
        {
            var settings = SettingsManager.Settings;
            return settings.LowQuality.Value ? 0f : settings.VenueHaze.Value switch
            {
                VenueHazeMode.Full  => 1f,
                VenueHazeMode.Light => 0.5f,
                _                   => 0f
            };
        }

        private void CreateHaze()
        {
            var venue = GetComponentInParent<BundleBackgroundManager>();
            if (venue == null || _bakedSurfaces.Count == 0)
            {
                return;
            }

            _oldFog = venue.GetComponentsInChildren<StageElement>(true).Where(i => i.ElementType == StageElementType.Fog)
                .Select(i => i.GetComponent<Renderer>()).ToArray();
            // The venue's own band, which the characters of the players replace later
            var band = venue.GetComponentsInChildren<VenueCharacter>(true).Select(i => i.transform.position).ToArray();
            if (band.Length > 0)
            {
                _bandMiddle = band.Aggregate((a, b) => a + b) / band.Length;
                _bandMiddle.y = band.Min(i => i.y);
            }

            _hazeCameras = venue.GetComponentsInChildren<Camera>(true);
            _hazeSources = venue.GetComponentsInChildren<Light>(true).Where(i => i.type != LightType.Directional).ToArray();
            _hazeGlow = new Vector4[_hazeSources.Length];

            // The haze needs to know how far away everything is, which it only does for what is drawn as opaque. The crowd
            // comes later by default.
            var materials = venue.GetComponentsInChildren<Renderer>(true).SelectMany(i => i.sharedMaterials)
                .Where(i => i != null && i.HasFloat(_zWrite)).Distinct().ToArray();
            foreach (var material in materials)
            {
                if (material.renderQueue > LAST_OPAQUE_QUEUE && material.GetFloat(_zWrite) > 0f)
                {
                    material.renderQueue = LAST_OPAQUE_QUEUE;
                }
            }

            // Some venues draw see-through surfaces so late that they would stand out black in front of the haze. They keep
            // their order.
            var late = materials.Where(i => i.renderQueue >= HAZE_QUEUE).ToArray();
            var queues = late.Select(i => i.renderQueue).Distinct().OrderBy(i => i).ToList();
            foreach (var material in late)
            {
                material.renderQueue = HAZE_QUEUE - queues.Count + queues.IndexOf(material.renderQueue);
            }

            // The shader stretches this over the whole screen
            var go = new GameObject("Haze", typeof(MeshFilter)) { layer = venue.gameObject.layer };
            go.transform.SetParent(transform, false);
            go.GetComponent<MeshFilter>().sharedMesh = new Mesh
            {
                vertices = new[] { new Vector3(-1f, -1f), new Vector3(-1f, 3f), new Vector3(3f, -1f) },
                triangles = new[] { 0, 1, 2 },
                bounds = new Bounds(Vector3.zero, Vector3.one * 1000f)
            };
            _haze = go.AddComponent<MeshRenderer>();
            _haze.sharedMaterial = new Material(Shader.Find("YARG/Venue/VenueHaze"));
            _haze.shadowCastingMode = ShadowCastingMode.Off;
            _haze.enabled = false;
        }

        private void UpdateHaze(float deltaTime)
        {
            if (_haze == null)
            {
                return;
            }

            float level = GetHazeLevel();
            if (level != _hazeLevel)
            {
                _hazeLevel = level;
                _haze.enabled = level > 0f;
                Shader.SetGlobalFloat(_venueHaze, level);
                foreach (var venueCamera in _hazeCameras)
                {
                    venueCamera.GetUniversalAdditionalCameraData().requiresDepthTexture = level > 0f;
                }

                foreach (var fog in _oldFog)
                {
                    fog.enabled = level == 0f;
                }
            }

            if (level == 0f)
            {
                return;
            }

            // Haze glows on for a moment, so that strobes do not make the whole screen flash.
            float blend = 1f - Mathf.Exp(-4f * deltaTime);
            var stageLight = Vector4.zero;
            int count = 0;
            for (int i = 0; i < _hazeSources.Length; i++)
            {
                var source = _hazeSources[i];
                var position = source.transform.position;
                var color = source.isActiveAndEnabled ? (Vector4) source.color.linear * source.intensity : Vector4.zero;
                _hazeGlow[i] = Vector4.Lerp(_hazeGlow[i], color, blend);
                stageLight += _hazeGlow[i] / ((position - _bandMiddle).sqrMagnitude + 1f);
                if (count == MOST_HAZE_LIGHTS || _hazeGlow[i].sqrMagnitude < 1e-4f)
                {
                    continue;
                }

                _hazeColorValues[count] = _hazeGlow[i];
                _hazePositionValues[count] = position;
                _hazePositionValues[count].w = source.type == LightType.Spot ? Mathf.Cos(source.spotAngle * 0.5f * Mathf.Deg2Rad) : -2f;
                _hazeDirectionValues[count] = source.transform.forward;
                count++;
            }

            // Four spotlights on the band are far brighter than what the fog should show.
            stageLight /= 1f + Mathf.Max(stageLight.x, stageLight.y, stageLight.z);

            _fogLevel = Mathf.MoveTowards(_fogLevel, _stage != null && _stage.IsFogOn ? 1f : 0f, deltaTime * 0.4f);

            var material = _haze.sharedMaterial;
            material.SetVectorArray(_hazeLights, _hazePositionValues);
            material.SetVectorArray(_hazeDirections, _hazeDirectionValues);
            material.SetVectorArray(_hazeColors, _hazeColorValues);
            material.SetInteger(_hazeLightCount, count);
            material.SetVector(_hazeStage, _bandMiddle);
            material.SetVector(_hazeStageLight, stageLight);
            material.SetFloat(_stageFog, _fogLevel);
        }

        private void DestroyHaze()
        {
            Shader.SetGlobalFloat(_venueHaze, 0f);
            if (_haze != null)
            {
                Destroy(_haze.sharedMaterial);
                Destroy(_haze.GetComponent<MeshFilter>().sharedMesh);
            }
        }
    }
}
