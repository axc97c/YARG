using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cinemachine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using YARG.Venue;
using Object = UnityEngine.Object;
using VenueCamera = YARG.Venue.VenueCamera.VenueCamera;

namespace YARG.Editor
{
    // Fits the band, crowd and cameras to the venue's real geometry. Every raycast here is against the
    // temporary mesh colliders added by AddTempColliders.
    public static partial class VenuePilotBuilder
    {
        private static readonly string[] MEMBERS = { "singpos", "drumpos", "guitarpos", "basspos" };

        /// <summary>Highest upward-facing surface below <paramref name="p"/>, or null if there is none within reach.</summary>
        private static float? FloorBelow(Vector3 p, float reach, ICollection<Collider> only = null)
        {
            var hits = Physics.RaycastAll(p, Vector3.down, reach)
                .Where(h => Mathf.Abs(h.normal.y) > 0.6f && (only == null || only.Contains(h.collider))).ToArray();
            return hits.Length > 0 ? hits.Max(h => h.point.y) : null;
        }

        /// <summary>
        /// Stands each band member on the nearest flat, unobstructed piece of stage to where the layout puts them.
        /// </summary>
        /// <param name="soles">Height of each member's origin above the floor in Festival.</param>
        private static void GroundBand(Transform band, float stageY, Vector3? kit, Dictionary<string, float> soles)
        {
            var placed = new List<Vector3>();
            foreach (string name in MEMBERS)
            {
                var member = band.Find(name);
                bool drums = name == "drumpos";
                Vector3 want = drums && kit != null ? kit.Value : member.position;
                float wantY = drums && kit != null ? kit.Value.y : stageY;
                float radius = drums ? 0.8f : 0.3f;

                Vector3? best = null;
                float bestCost = float.MaxValue;
                for (float dist = 0f; dist <= 4f && dist < bestCost; dist += 0.25f)
                {
                    int steps = dist == 0f ? 1 : 16;
                    for (int i = 0; i < steps; i++)
                    {
                        Vector3 p = Flat(want) + Quaternion.Euler(0, i * 360f / steps, 0) * Vector3.forward * dist;
                        float? centre = FloorBelow(p + Vector3.up * (wantY + 1.9f), 4.5f);
                        if (centre == null) continue;
                        float low = centre.Value, high = centre.Value;
                        bool supported = true;
                        for (int k = 0; k < 8 && supported; k++)
                        {
                            Vector3 edge = p + Quaternion.Euler(0, k * 45f, 0) * Vector3.forward * radius;
                            float? h = FloorBelow(edge + Vector3.up * (centre.Value + 0.4f), 1.2f);
                            supported = h != null;
                            if (h == null) continue;
                            low = Mathf.Min(low, h.Value);
                            high = Mathf.Max(high, h.Value);
                        }
                        if (!supported) continue;

                        Vector3 foot = new(p.x, centre.Value, p.z);
                        float spacing = placed.Count == 0 ? 9f : placed.Min(o => Flat(o - foot).magnitude);
                        bool blocked = Physics.CheckCapsule(foot + Vector3.up * (radius + 0.15f), foot + Vector3.up * 1.6f, radius);
                        float cost = dist + Mathf.Abs(centre.Value - wantY) * 1.5f + Mathf.Max(0f, high - low - 0.08f) * 6f
                            + (blocked ? 2f : 0f) + Mathf.Max(0f, (drums ? 1.7f : 1.3f) - spacing) * 3f;
                        if (cost < bestCost) (best, bestCost) = (foot, cost);
                    }
                }

                Vector3 from = member.position;
                if (best != null) member.position = best.Value + Vector3.up * soles[name];
                placed.Add(member.position);
                Debug.Log($"[Place] {member.gameObject.scene.name} {name}: moved {(member.position - from).ToString("F2")} cost={bestCost:0.00}");
            }
        }

        /// <summary>Stands every crowd member on the venue's floor; those with nowhere sensible to stand are hidden.</summary>
        private static void GroundCrowd(Transform crowd, Transform band, Vector3 front, float stageY, float sole)
        {
            var members = MEMBERS.Select(m => band.Find(m).position).ToArray();
            Vector3 singer = members[0];
            int hidden = 0, total = 0;
            foreach (var person in CrowdMembers(crowd))
            {
                total++;
                Vector3 p = person.position;
                float? floor = FloorBelow(new Vector3(p.x, stageY + 1.5f, p.z), 12f);
                bool onStage = floor > stageY - 0.25f && Vector3.Dot(p - singer, front.normalized) < 2.5f;
                bool ok = floor != null && !onStage && members.All(m => Flat(m - p).magnitude > 2f);
                if (ok)
                {
                    person.position = new Vector3(p.x, floor.Value + sole, p.z);
                    Vector3 foot = new(p.x, floor.Value, p.z);
                    ok = !Physics.CheckCapsule(foot + Vector3.up * 0.5f, foot + Vector3.up * 1.4f, 0.15f);
                }
                if (ok) continue;
                person.gameObject.SetActive(false);
                hidden++;
            }
            Debug.Log($"[Place] {crowd.gameObject.scene.name} crowd: {total - hidden} of {total} kept");
        }

        private static List<Transform> CrowdMembers(Transform crowd) =>
            crowd.GetComponentsInChildren<MeshRenderer>().Select(r => r.transform).ToList();

        /// <summary>One of the band's camera rigs, evaluated as it will be in game: animated and aimed by Cinemachine.</summary>
        private class Rig
        {
            public string Name;
            public Transform Root, Mount;
            public Camera Camera;
            public CinemachineVirtualCamera Vcam;
            public CinemachineTransposer Follow;
            public AnimationClip Clip;
            public Transform[] Members;
            public bool Closeup;
            public Vector3 ClipStart, FollowOffset, HomeOffset;
            public float Fov;

            public Vector3 Target => Members.Length == 0
                ? Vector3.zero
                : Members.Aggregate(Vector3.zero, (s, m) => s + m.position) / Members.Length + Vector3.up * 1.2f;

            /// <summary>Puts the rig in its in-game pose at a point (0-1) of its looping move.</summary>
            public void Sample(float t)
            {
                if (Clip != null) Clip.SampleAnimation(Root.gameObject, Clip.length * t);
                if (Vcam != null) Vcam.InternalUpdateCameraState(Vector3.up, -1f);
            }
        }

        private static List<Rig> FindRigs(GameObject venue)
        {
            var band = venue.transform.Find("Band");
            var rigs = venue.transform.Find("Camera Manager");
            // Group shots aim at the middle of several members, which is only recalculated at runtime.
            foreach (var group in venue.GetComponentsInChildren<CinemachineTargetGroup>(true)) group.DoUpdate();
            return rigs.GetComponentsInChildren<VenueCamera>(true).Select(vc =>
            {
                var vcam = vc.GetComponentInParent<CinemachineVirtualCamera>(true);
                var animator = vcam.GetComponent<Animator>();
                var clip = animator != null && animator.runtimeAnimatorController != null
                    ? animator.runtimeAnimatorController.animationClips.FirstOrDefault() : null;
                bool all = vc.name.StartsWith("All") || vc.name.StartsWith("Stage") || vc.name.Contains("No Drum");
                bool Has(string s) => vc.name.Contains(s) || (all && !(s == "Drums" && vc.name.Contains("No Drum")));
                var members = new[] { ("Vocals", "singpos"), ("Drums", "drumpos"), ("Guitar", "guitarpos"), ("Bass", "basspos") }
                    .Where(m => Has(m.Item1)).Select(m => band.Find(m.Item2)).ToArray();
                var follow = vcam.GetCinemachineComponent<CinemachineTransposer>();
                if (clip != null) clip.SampleAnimation(vcam.gameObject, 0f);
                return new Rig
                {
                    Name = vc.name, Root = vcam.transform, Mount = vcam.transform.parent, Camera = vc.GetComponent<Camera>(),
                    Vcam = vcam, Follow = follow, Clip = clip, Members = members,
                    Closeup = vc.name.Contains("Closeup") || vc.name.Contains("Kick"),
                    ClipStart = vcam.transform.localPosition, FollowOffset = follow != null ? follow.m_FollowOffset : Vector3.zero,
                    Fov = vcam.m_Lens.FieldOfView
                };
            }).ToList();
        }

        /// <summary>
        /// How good a rig's current view is, from 0 to 1: are its band members in frame with nothing in the way,
        /// and is the rest of the picture free of things right in front of the lens.
        /// </summary>
        private static float Quality(Rig rig, Transform[] band)
        {
            Vector3 eye = rig.Camera.transform.position;
            float distance = rig.Members.Length > 0 ? Vector3.Distance(eye, rig.Target) : 6f;
            if (_crowd.Count > 0 && eye.y < _crowd.Min(c => c.y) + 0.1f) return 0f; // below the floor

            float seen = 1f;
            if (rig.Closeup)
            {
                seen = Physics.Raycast(eye, rig.Camera.transform.forward, Mathf.Max(0.1f, distance - 0.6f)) ? 0f : 1f;
            }
            else if (rig.Members.Length > 0)
            {
                seen = 0f;
                float least = 1f;
                foreach (var m in rig.Members)
                {
                    float before = seen;
                    foreach (float height in new[] { 0.7f, 1.15f, 1.5f })
                    {
                        Vector3 p = m.position + Vector3.up * height, view = rig.Camera.WorldToViewportPoint(p);
                        bool inFrame = view.z > 0 && view.x is > 0.02f and < 0.98f && view.y is > 0.02f and < 0.98f;
                        bool clear = !Physics.Raycast(eye, p - eye, Vector3.Distance(eye, p) - 0.35f);
                        bool behindOther = band.Any(o => o != m && SegmentDistance(eye, p, o.position) < 0.3f)
                            || height == 1.5f && BehindCrowd(eye, p);
                        seen += (clear ? behindOther ? 0.45f : 0.7f : 0f) + (inFrame ? 0.3f : 0f);
                    }
                    least = Mathf.Min(least, (seen - before) / 3f);
                }
                // One hidden member spoils a group shot, so the worst-seen one counts for half.
                seen = 0.5f * seen / (rig.Members.Length * 3) + 0.5f * least;
            }

            float nearLimit = Mathf.Min(distance * 0.45f, 3f), blocked = 0f;
            for (int x = 0; x < 5; x++)
            {
                for (int y = 0; y < 3; y++)
                {
                    var ray = rig.Camera.ViewportPointToRay(new Vector3(0.1f + x * 0.2f, 0.17f + y * 0.33f));
                    if (Physics.Raycast(eye, ray.direction, out var hit, nearLimit)) blocked += hit.distance < 0.6f ? 2f : 1f;
                }
            }
            if (InSomething(rig)) return 0f;
            float quality = 0.65f * seen + 0.35f * (1f - Mathf.Min(1f, blocked / 15f * 1.5f));
            if (Physics.CheckSphere(eye, 0.15f)) quality -= 0.4f;
            if (!rig.Closeup && band.Any(m => Flat(m.position - eye).magnitude < 0.7f && eye.y < m.position.y + 2f)) quality -= 0.4f;
            // Heads right in front of the lens; far shots have to look over the crowd.
            quality -= 0.08f * Mathf.Min(5, _crowd.Count(c => c.y + 2f > eye.y && Flat(c - eye).magnitude < 3f
                && Vector3.Dot(Flat(c - eye), rig.Camera.transform.forward) > 0f));
            return quality;
        }

        private const int SEE_THROUGH = 2; // Unity's "Ignore Raycast" layer

        /// <summary>Whether leaves or a person fill much of the picture from right in front of the lens.</summary>
        private static bool InSomething(Rig rig)
        {
            Vector3 eye = rig.Camera.transform.position, forward = rig.Camera.transform.forward;
            if (_crowd.Any(c => eye.y > c.y && eye.y < c.y + 2.3f && Flat(c - eye).magnitude < 1.1f && Vector3.Dot(Flat(c - eye), forward) > 0f)) return true;
            int hits = 0;
            for (int i = 0; i < 9; i++)
            {
                var ray = rig.Camera.ViewportPointToRay(new Vector3(0.2f + i % 3 * 0.3f, 0.2f + i / 3 * 0.3f));
                if (Physics.Raycast(eye, ray.direction, 2f, 1 << SEE_THROUGH)) hits++;
            }
            return hits >= 4;
        }

        private static List<Vector3> _crowd = new();

        /// <summary>Name of a venue's own crowd: one mesh of camera-facing quads, with each quad's middle as its normals.</summary>
        internal const string SPRITE_CROWD = "Sprite Crowd";

        private static void RecordCrowd(GameObject venue)
        {
            _crowd = CrowdMembers(venue.transform.Find("Crowd")).Where(c => c.gameObject.activeInHierarchy).Select(c => c.position).ToList();
            foreach (var mesh in Match(venue, SPRITE_CROWD).SelectMany(t => t.GetComponents<MeshFilter>()).Select(f => f.sharedMesh))
            {
                _crowd.AddRange(mesh.vertices.Zip(mesh.normals, (corner, middle) => (corner, middle)).Where(v => v.corner.y < v.middle.y)
                    .Select(v => new Vector3(v.middle.x, v.corner.y, v.middle.z)).Distinct());
            }
        }

        // The crowd has its hands up.
        private static bool BehindCrowd(Vector3 eye, Vector3 face) => _crowd.Any(c => SegmentDistance(eye, face, c, 2.1f) < 0.4f);

        // Horizontal distance from a standing person at `feet` to the line of sight, where the line passes at body height.
        private static float SegmentDistance(Vector3 a, Vector3 b, Vector3 feet, float height = 1.8f)
        {
            Vector3 d = Flat(b - a);
            float t = Mathf.Clamp01(Vector3.Dot(Flat(feet - a), d) / Mathf.Max(d.sqrMagnitude, 0.01f));
            Vector3 p = Vector3.Lerp(a, b, t);
            return t > 0.95f || p.y > feet.y + height ? 99f : Flat(p - feet).magnitude;
        }

        private static float WorstQuality(Rig rig, Transform[] band)
        {
            float worst = 1f;
            foreach (float t in rig.Clip != null ? new[] { 0f, 0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f, 0.7f, 0.8f, 0.9f } : new[] { 0f })
            {
                rig.Sample(t);
                worst = Mathf.Min(worst, Quality(rig, band));
            }
            rig.Sample(0f);
            return worst;
        }

        /// <summary>
        /// Places every camera for a clear view of its band members. The rigs' animations write absolute
        /// Festival positions every frame, so each rig goes under a mount and the mount is what gets moved.
        /// Starts from the Festival framing and searches outwards for the nearest unobstructed position.
        /// </summary>
        private static void PlaceCameras(GameObject venue, float scale, float stageY)
        {
            var bandRoot = venue.transform.Find("Band");
            var band = MEMBERS.Select(m => bandRoot.Find(m)).ToArray();
            var managerRotation = venue.transform.Find("Camera Manager").rotation;
            RecordCrowd(venue);

            foreach (var rig in FindRigs(venue))
            {
                rig.HomeOffset = _homeOffsets[rig.Name];
                var mount = new GameObject(rig.Name + " Mount").transform;
                mount.SetParent(rig.Mount, false);
                rig.Root.SetParent(mount, false);
                rig.Mount = mount;

                Vector3 anchor = rig.Members.Length > 0 ? rig.Target : bandRoot.Find("singpos").position + Vector3.up * 1.2f;
                if (rig.Vcam.LookAt == null && rig.Members.Length > 0)
                {
                    // Several group shots aim at a piece of Festival's stage; here they aim at the middle of the group.
                    var aim = new GameObject(rig.Name + " Target").transform;
                    aim.SetParent(venue.transform, false);
                    var composer = rig.Vcam.GetCinemachineComponent<CinemachineComposer>();
                    aim.SetPositionAndRotation(anchor - (composer != null ? composer.m_TrackedObjectOffset : Vector3.zero), Quaternion.identity);
                    rig.Vcam.LookAt = aim;
                }
                // A single performer is framed as in Festival; group shots follow the spread of the band.
                Vector3 home = rig.HomeOffset * (rig.Members.Length == 1 ? Mathf.Min(1f, scale) : scale);

                void Apply(float yaw, float f, float dy, float motion)
                {
                    var turn = Quaternion.Euler(0, yaw, 0);
                    if (rig.Follow != null)
                    {
                        rig.Follow.m_FollowOffset = turn * rig.FollowOffset * f + Vector3.up * dy * 0.3f;
                        return;
                    }
                    Vector3 offset = turn * home * f + Vector3.up * dy;
                    mount.rotation = managerRotation;
                    mount.localScale = Vector3.one * motion;
                    mount.position = anchor + offset - managerRotation * rig.ClipStart * motion;
                    float fov = Mathf.Max(8f, WidenFov(rig.Fov, offset.magnitude / rig.HomeOffset.magnitude));
                    rig.Camera.fieldOfView = fov;
                    rig.Vcam.m_Lens.FieldOfView = fov;
                }

                var options = new List<(float score, float yaw, float f, float dy)>();
                foreach (float yaw in new[] { 0f, 12f, -12f, 25f, -25f, 40f, -40f, 60f, -60f, 90f, -90f })
                {
                    foreach (float f in new[] { 1f, 0.8f, 0.62f, 0.45f, 0.32f, 0.22f, 1.25f })
                    {
                        foreach (float dy in new[] { 0f, 0.5f, 1.2f, 2.5f, -0.5f, -1.2f })
                        {
                            Vector3 eye = anchor + Quaternion.Euler(0, yaw, 0) * home * f + Vector3.up * dy;
                            if (rig.Follow == null && (Vector3.Distance(eye, anchor) < 1.2f || eye.y < stageY - 1f)) continue;
                            Apply(yaw, f, dy, scale);
                            rig.Sample(0f);
                            float cost = Mathf.Abs(yaw) * 0.0025f + Mathf.Abs(1f - f) * 0.2f + Mathf.Abs(dy) * 0.05f;
                            options.Add((Quality(rig, band) - cost, yaw, f, dy));
                        }
                    }
                }

                (float score, float quality, float yaw, float f, float dy, float motion) best = (float.MinValue, 0, 0, 1, 0, scale);
                foreach (var o in options.OrderByDescending(o => o.score).Take(12))
                {
                    foreach (float motion in new[] { Mathf.Min(1f, scale * o.f), 0.2f })
                    {
                        Apply(o.yaw, o.f, o.dy, motion);
                        float quality = WorstQuality(rig, band);
                        float cost = Mathf.Abs(o.yaw) * 0.0025f + Mathf.Abs(1f - o.f) * 0.2f + Mathf.Abs(o.dy) * 0.05f + (motion == 0.2f ? 0.05f : 0f);
                        if (quality - cost > best.score) best = (quality - cost, quality, o.yaw, o.f, o.dy, motion);
                        if (rig.Follow != null || rig.Clip == null) break;
                    }
                }
                Apply(best.yaw, best.f, best.dy, best.motion);
                if (!rig.Closeup && rig.Members.Length == 1 && rig.Vcam.GetCinemachineComponent<CinemachineComposer>() is { } frame)
                {
                    // Aim higher where the shot would cut off the top of the performer's head.
                    bool HeadCut(float t)
                    {
                        rig.Sample(t);
                        return rig.Camera.WorldToViewportPoint(rig.Members[0].position + Vector3.up * 1.85f).y > 0.98f;
                    }
                    for (int k = 0; k < 6 && new[] { 0f, 0.25f, 0.5f, 0.75f }.Any(HeadCut); k++) frame.m_TrackedObjectOffset.y += 0.1f;
                }
                rig.Sample(0f);
                EditorUtility.SetDirty(rig.Vcam);
                Debug.Log($"[Place] {venue.scene.name} cam {rig.Name}: quality={best.quality:0.00} yaw={best.yaw} dist={best.f} up={best.dy} motion={best.motion:0.00}");
            }
        }

        // Where each camera sits relative to its band members in Festival, turned to face the venue's way.
        private static readonly Dictionary<string, Vector3> _homeOffsets = new();

        private static void RecordHomeOffsets(GameObject venue)
        {
            _homeOffsets.Clear();
            foreach (var rig in FindRigs(venue))
            {
                Vector3 anchor = rig.Members.Length > 0 ? rig.Target : venue.transform.Find("Band/singpos").position + Vector3.up * 1.2f;
                _homeOffsets[rig.Name] = rig.Root.position - anchor;
            }
        }

        private static List<(VenueLight, Light, Color, float)> CueLights(GameObject venue) =>
            venue.GetComponentsInChildren<VenueLight>().Select(v => (v, v.GetComponent<Light>()))
                .Select(l => (l.v, l.Item2, l.Item2.color, l.Item2.intensity)).ToList();

        /// <summary>
        /// Turns down the lights that overexpose the band or the stage around it. The ports' own lights were set
        /// for a bare stage, and add to the band's. Every light's contribution is measured separately in linear
        /// light from around each performer, so each is dimmed by its own share and glowing signs do not count.
        /// </summary>
        private static void LimitExposure(GameObject venue)
        {
            const int W = 80, H = 60;
            // Linear brightness, where white is 1. The filmic (ACES) venues darken the picture, so they take more.
            bool filmic = venue.GetComponentsInChildren<Volume>().Any(v => v.sharedProfile != null
                && v.sharedProfile.TryGet<Tonemapping>(out var t) && t.mode.value == TonemappingMode.ACES);
            float limit = filmic ? 2.2f : 1.25f;
            var others = venue.scene.GetRootGameObjects().Where(r => r != venue && r.activeSelf).ToList();
            foreach (var root in others) root.SetActive(false);
            var (mode, ambient) = (RenderSettings.ambientMode, RenderSettings.ambientLight);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = Color.black;

            var driven = venue.GetComponentsInChildren<VenueLight>().ToDictionary(v => v.GetComponent<Light>());
            var lights = venue.GetComponentsInChildren<Light>().Where(l => l.enabled && l.intensity > 0f).ToArray();
            var original = lights.Select(l => (l.color, l.intensity)).ToArray();
            foreach (var l in lights) l.intensity = 0f;

            var meter = new GameObject("Meter").AddComponent<Camera>();
            SceneManager.MoveGameObjectToScene(meter.gameObject, venue.scene);
            meter.CopyFrom(venue.GetComponentInChildren<VenueCamera>(true).GetComponent<Camera>());
            meter.fieldOfView = 50f;
            meter.nearClipPlane = 0.3f;
            meter.clearFlags = CameraClearFlags.SolidColor;
            meter.backgroundColor = Color.black;
            meter.allowHDR = true;
            var target = new RenderTexture(W, H, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            meter.targetTexture = target;
            var texture = new Texture2D(W, H, TextureFormat.RGBAFloat, false, true);

            float[] Measure()
            {
                meter.Render();
                RenderTexture.active = target;
                texture.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                RenderTexture.active = null;
                return texture.GetPixels().Select(c => c.maxColorComponent).ToArray();
            }

            // brightness[view][light][pixel]
            var brightness = new List<float[][]>();
            foreach (string member in MEMBERS)
            {
                var m = venue.transform.Find("Band").Find(member);
                foreach (var offset in new[] { new Vector3(0, 0.3f, 2.4f), new Vector3(1.6f, 1f, -1.6f), new Vector3(-0.6f, 2.6f, 0.6f) })
                {
                    Vector3 middle = m.position + Vector3.up * 1.1f;
                    meter.transform.position = middle + m.rotation * offset;
                    meter.transform.LookAt(middle);
                    Measure();
                    var dark = Measure();
                    brightness.Add(lights.Select((l, i) =>
                    {
                        (l.color, l.intensity) = (driven.ContainsKey(l) ? Color.white : original[i].color, original[i].intensity);
                        var lit = Measure();
                        l.intensity = 0f;
                        return lit.Select((v, k) => Mathf.Max(0f, v - dark[k])).ToArray();
                    }).ToArray());
                }
            }

            var gain = Enumerable.Repeat(1f, lights.Length).ToArray();
            float before = 0f, after = 0f;
            for (int round = 0; round < 60; round++)
            {
                after = 0f;
                foreach (bool spotlight in new[] { false, true })
                {
                    foreach (var view in brightness)
                    {
                        // Performer spotlights only come on together with dimmed stage lights.
                        var level = lights.Select((l, i) => gain[i] * (!driven.TryGetValue(l, out var v) ? 1f
                            : v.IsSpotlight ? spotlight ? 1f : 0f
                            : !spotlight || v.Location == VenueLightLocation.Front ? 1f : 0.1f)).ToArray();
                        var total = new float[W * H];
                        for (int i = 0; i < lights.Length; i++)
                            for (int k = 0; k < total.Length; k++) total[k] += view[i][k] * level[i];
                        float bright = total.OrderBy(v => v).ElementAt((int) (total.Length * 0.96f));
                        after = Mathf.Max(after, bright);
                        if (bright <= limit * 1.03f) continue;

                        var share = lights.Select((_, i) =>
                        {
                            float sum = 0f;
                            for (int k = 0; k < total.Length; k++) if (total[k] >= bright) sum += view[i][k] * level[i];
                            return sum;
                        }).ToArray();
                        // The main contributors go down together, which keeps the mix of colours; minor ones stay.
                        float all = share.Sum();
                        for (int i = 0; i < gain.Length; i++) gain[i] *= Mathf.Pow(limit / bright, 0.5f * Mathf.Min(1f, share[i] / all / 0.1f));
                    }
                }
                if (round == 0) before = after;
                if (after <= limit * 1.03f) break;
            }

            for (int i = 0; i < lights.Length; i++) (lights[i].color, lights[i].intensity) = (original[i].color, original[i].intensity * gain[i]);
            Debug.Log($"[Place] {venue.scene.name} exposure: {before:0.0} -> {after:0.0}; " + string.Join(", ",
                lights.Select((l, i) => (l.name, gain[i])).Where(l => l.Item2 < 0.98f).Select(l => $"{l.name} x{l.Item2:0.00}")));
            Object.DestroyImmediate(meter.gameObject);
            (RenderSettings.ambientMode, RenderSettings.ambientLight) = (mode, ambient);
            foreach (var root in others) root.SetActive(true);
        }

        /// <summary>
        /// Batch check of built scenes: logs every camera's in-game view quality and saves one contact sheet per
        /// venue with all its cameras. Args: -pilotList (scene paths, one per line) -pilotOut C:\outdir
        /// </summary>
        public static void Audit()
        {
            var args = System.Environment.GetCommandLineArgs();
            string outDir = args[System.Array.IndexOf(args, "-pilotOut") + 1];
            foreach (string line in File.ReadAllLines(args[System.Array.IndexOf(args, "-pilotList") + 1]).Where(l => l.Trim().Length > 0))
            {
                string scene = line.Split('|')[0].Trim().Replace(".unity", "_Band.unity");
                AuditVenue(FindVenue(EditorSceneManager.OpenScene(scene, OpenSceneMode.Single)), outDir);
            }
            EditorApplication.Exit(0);
        }

        private static void AuditVenue(GameObject venue, string outDir)
        {
            const int W = 384, H = 216, COLUMNS = 6;
            Directory.CreateDirectory(outDir);
            foreach (var root in venue.scene.GetRootGameObjects().Where(r => r != venue)) root.SetActive(false);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = Color.white * 0.1f;
            ApplyCue(CueLights(venue), "default");
            RecordCrowd(venue);

            var bandRoot = venue.transform.Find("Band");
            var band = MEMBERS.Select(m => bandRoot.Find(m)).ToArray();
            bool hitBackfaces = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            var ignore = new[] { "Band", "Crowd" }.Select(n => venue.transform.Find(n).gameObject).ToArray();
            foreach (var g in ignore) g.SetActive(false);
            var colliders = AddTempColliders(venue);
            foreach (var g in ignore) g.SetActive(true);

            var rigs = FindRigs(venue).OrderBy(r => r.Name).Concat(FindShots(venue, band)).ToList();
            var sheet = new Texture2D(W * COLUMNS, H * Mathf.CeilToInt(rigs.Count / (float) COLUMNS), TextureFormat.RGB24, false);
            var target = new RenderTexture(W, H, 24);
            var report = new List<string>();
            for (int i = 0; i < rigs.Count; i++)
            {
                var rig = rigs[i];
                report.Add($"{venue.scene.name},{i / COLUMNS + 1}.{i % COLUMNS + 1},{rig.Name},{WorstQuality(rig, band):0.00}");
                rig.Sample(0.3f);
                rig.Camera.gameObject.SetActive(true);
                rig.Camera.targetTexture = target;
                rig.Camera.Render();
                rig.Camera.Render();
                rig.Camera.targetTexture = null;
                RenderTexture.active = target;
                sheet.ReadPixels(new Rect(0, 0, W, H), i % COLUMNS * W, sheet.height - (i / COLUMNS + 1) * H);
            }
            RenderTexture.active = null;
            File.WriteAllBytes(Path.Combine(outDir, venue.scene.name + ".png"), sheet.EncodeToPNG());
            File.AppendAllLines(Path.Combine(outDir, "audit.csv"), report);
            RemoveColliders(colliders);
            Physics.queriesHitBackfaces = hitBackfaces;
        }
    }
}
