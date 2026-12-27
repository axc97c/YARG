using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace YARG.Venue
{
    /// <summary>
    /// Some more beams from the lamps of a converted venue, which sweep over its crowd to the beat and light up the people
    /// there. They have the colours of the stage.
    /// </summary>
    public class CrowdBeams
    {
        private const int COUNT = 6; // also in CrowdLight.hlsl
        private const string STAGE_BEAMS = "Beams ";
        private const float LAMP_RADIUS = 0.12f, RADIUS = 1.5f; // at the lamp, and among the crowd
        private const float ON_CROWD = 3f, IN_AIR = 0.6f;

        private static readonly int _from = Shader.PropertyToID("_CrowdBeamFrom"), _along = Shader.PropertyToID("_CrowdBeamAlong"),
            _color = Shader.PropertyToID("_CrowdBeamColor"), _emission = Shader.PropertyToID("_EmissionColor");

        private readonly Transform _crowd;
        private readonly Vector3 _middle, _reach; // of where most people are
        private readonly List<(Vector3 lamp, VenueLightLocation side)> _lamps = new();
        private readonly List<(Mesh mesh, MeshRenderer renderer)> _drawn = new();
        private readonly Material _material;
        private readonly MaterialPropertyBlock _block = new();
        private readonly Vector4[] _froms = new Vector4[COUNT], _alongs = new Vector4[COUNT], _colors = new Vector4[COUNT];

        public CrowdBeams(Transform crowd, CrowdPlaces.Place[] places)
        {
            _crowd = crowd;
            foreach (var place in places) _middle += place.Feet / places.Length;
            foreach (var place in places)
            {
                var off = place.Feet - _middle;
                _reach += new Vector3(off.x * off.x, 0f, off.z * off.z) / places.Length;
            }
            _reach = new Vector3(Mathf.Sqrt(_reach.x), 0f, Mathf.Sqrt(_reach.z));

            var lamps = crowd.parent.GetComponentsInChildren<MeshFilter>(true).Where(m => m.name.StartsWith(STAGE_BEAMS)).SelectMany(m =>
            {
                var side = m.name.EndsWith("Left") ? VenueLightLocation.Left : m.name.EndsWith("Right") ? VenueLightLocation.Right : VenueLightLocation.Center;
                return m.sharedMesh.vertices.Where((_, i) => i % 4 == 0).Select(lamp => (lamp, side));
            }).Where(l => l.lamp.y > _middle.y + 2.5f).OrderByDescending(l => l.lamp.y).ToArray();
            // The higher half of them, from left to right
            var high = lamps.Take(Mathf.Max(COUNT, lamps.Length / 2)).OrderBy(l => l.lamp.x).ToArray();
            int count = Mathf.Min(COUNT, high.Length);
            for (int i = 0; i < count; i++) _lamps.Add(high[count == 1 ? 0 : i * (high.Length - 1) / (count - 1)]);

            _material = new Material(Shader.Find("YARG/Venue/NeversoftBeam"));
            _material.SetFloat("_Strength", IN_AIR);
            _material.SetFloat("_Sway", 0f);
            for (int i = 0; i < _lamps.Count; i++)
            {
                var go = new GameObject("Crowd Beam", typeof(MeshFilter), typeof(MeshRenderer)) { layer = crowd.gameObject.layer };
                go.transform.SetParent(crowd, false);
                var mesh = new Mesh { name = "Crowd Beam" };
                mesh.SetVertices(Enumerable.Repeat(_lamps[i].lamp, 4).ToArray());
                mesh.SetUVs(0, new[] { new Vector2(-1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-1f, 1f) }
                    .Select(c => new Vector4(c.x, c.y, LAMP_RADIUS, RADIUS)).ToArray());
                mesh.SetIndices(new[] { 0, 1, 2, 3 }, MeshTopology.Quads, 0);
                mesh.bounds = new Bounds(_middle, Vector3.one * 200f); // it moves
                go.GetComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = _material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                _drawn.Add((mesh, renderer));
            }
        }

        public void Update(in StageLight light, double beat)
        {
            for (int i = 0; i < _lamps.Count; i++)
            {
                var (lamp, side) = _lamps[i];
                // Once from side to side in 16 beats, neighbours against each other
                float turn = (float) (beat * Mathf.PI / 16.0) + i * 2.4f;
                var target = _middle + new Vector3(Mathf.Sin(turn) * _reach.x * 1.4f, CrowdPlaces.CARD_HEIGHT / 2f, Mathf.Sin(turn * 0.7f + i) * _reach.z * 1.2f);
                var along = target - lamp;
                var color = side switch { VenueLightLocation.Left => light.Left, VenueLightLocation.Right => light.Right, _ => light.Center };

                _froms[i] = _crowd.TransformPoint(lamp);
                _alongs[i] = _crowd.TransformDirection(along);
                _alongs[i].w = RADIUS;
                _colors[i] = color.linear * ON_CROWD;

                var (mesh, renderer) = _drawn[i];
                mesh.SetNormals(new[] { along, along, along, along });
                _block.SetColor(_emission, color);
                renderer.SetPropertyBlock(_block);
            }
            Shader.SetGlobalVectorArray(_from, _froms);
            Shader.SetGlobalVectorArray(_along, _alongs);
            Shader.SetGlobalVectorArray(_color, _colors);
        }

        /// <summary>For a crowd without beams, as the last venue may have had some.</summary>
        public static void Clear() => Shader.SetGlobalVectorArray(_color, new Vector4[COUNT]);

        public void Destroy()
        {
            Object.DestroyImmediate(_material);
            foreach (var (mesh, _) in _drawn) Object.DestroyImmediate(mesh);
        }
    }
}
