using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using YARG.Venue.Stage;

namespace YARG.Venue
{
    // Flame jets for the pyro of converted venues, which has only sparks of its own, and the light that they throw on the
    // band, the front rows and the haze. The shader is VenueFlame.
    public partial class LightManager
    {
        private const float FLAME_LIGHT = 60f;

        private static readonly int _flameLevel = Shader.PropertyToID("_Level");

        private readonly List<Light> _flameLights = new();

        private StageManager _stage;

        private Material _flameMaterial;
        private Mesh     _flameMesh;
        private int      _pyroCount;
        private float    _flameAge = float.MaxValue;

        /// <summary>
        /// How high the flames are at a time after the cue, from 0 to 1. They burst out at once, or rise slowly and stay
        /// low when flashing lights are reduced.
        /// </summary>
        private static float GetFlameLevel(float age, bool reduceFlashing) => reduceFlashing
            ? 0.4f * Mathf.SmoothStep(0f, 1f, age / 0.8f) * Mathf.SmoothStep(1f, 0f, (age - 1f) / 1.2f)
            : Mathf.Clamp01(age / 0.08f) * Mathf.SmoothStep(1f, 0f, (age - 0.6f) / 0.9f);

        private void CreateFlames()
        {
            var venue = GetComponentInParent<BundleBackgroundManager>();
            if (venue == null || _bakedSurfaces.Count == 0)
            {
                return;
            }

            _stage = venue.GetComponentInChildren<StageManager>(true);
            _flameMaterial = new Material(Shader.Find("YARG/Venue/VenueFlame"));
            // The shader turns it to the camera
            _flameMesh = new Mesh
            {
                vertices = new[] { new Vector3(-1f, 0f), new Vector3(-1f, 1f), new Vector3(1f, 1f), new Vector3(1f, 0f) },
                triangles = new[] { 0, 1, 2, 0, 2, 3 },
                bounds = new Bounds(new Vector3(0f, 3.5f, 0f), new Vector3(3f, 7f, 3f))
            };

            foreach (var pyro in venue.GetComponentsInChildren<StageElement>(true))
            {
                // The others hang from the ceiling and rain sparks.
                if (pyro.ElementType != StageElementType.Pyro || !pyro.name.Contains("Low"))
                {
                    continue;
                }

                var go = new GameObject("Flame", typeof(MeshFilter), typeof(MeshRenderer)) { layer = venue.gameObject.layer };
                go.transform.position = pyro.transform.TransformPoint(pyro.GetComponent<ParticleSystem>().shape.position);
                go.transform.SetParent(transform, true);
                go.GetComponent<MeshFilter>().sharedMesh = _flameMesh;
                var flame = go.GetComponent<MeshRenderer>();
                flame.sharedMaterial = _flameMaterial;
                flame.shadowCastingMode = ShadowCastingMode.Off;

                var lamp = new GameObject("Flame Light").AddComponent<Light>();
                lamp.transform.SetParent(go.transform, false);
                lamp.transform.localPosition = new Vector3(0f, 4f, 0f);
                lamp.type = LightType.Point;
                lamp.color = new Color(1f, 0.5f, 0.15f);
                lamp.range = 18f;
                _flameLights.Add(lamp);
            }

            SetFlames(0f);
        }

        private void UpdateFlames(float deltaTime)
        {
            if (_flameLights.Count == 0 || _stage == null)
            {
                return;
            }

            if (_stage.PyroCount != _pyroCount)
            {
                _pyroCount = _stage.PyroCount;
                _flameAge = 0f;
            }

            _flameAge += deltaTime;
            SetFlames(GetFlameLevel(_flameAge, VenueFlashReducer.IsEnabled));
        }

        private void SetFlames(float level)
        {
            _flameMaterial.SetFloat(_flameLevel, level);
            foreach (var lamp in _flameLights)
            {
                lamp.intensity = FLAME_LIGHT * level;
                lamp.transform.parent.gameObject.SetActive(level > 0f);
            }
        }

        private void DestroyFlames()
        {
            if (_flameMaterial != null)
            {
                Destroy(_flameMaterial);
                Destroy(_flameMesh);
            }
        }
    }
}
