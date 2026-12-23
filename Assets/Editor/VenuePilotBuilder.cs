using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using YARG.Helpers;
using YARG.Venue;
using YARG.Venue.VolumeComponents;
using Object = UnityEngine.Object;
using CameraManager = YARG.Venue.VenueCamera.CameraManager;
using VenueCamera = YARG.Venue.VenueCamera.VenueCamera;

namespace YARG.Editor
{
    /// <summary>
    /// Copies the AXL Festival band, crowd and camera rig into a ported venue scene. The singer is
    /// placed at the venue's microphone (or, without one, where the venue's original camera looks)
    /// and the band faces away from the drum kit (or towards the original camera). The result is
    /// saved as "&lt;scene&gt;_Band.unity" next to the source. The venue assets are kept out of the repo in
    /// _venues/UnityAssets; copy its Assets folder into the project before running this.
    /// </summary>
    public static class VenuePilotBuilder
    {
        private const string FESTIVAL_SCENE = "Assets/Authoring/Venue/Festival.unity";
        private static readonly string[] CHECK_SHOTS = { "Stage Cam", "All Near", "Vocals", "Drums" };

        /// <summary>
        /// Batch entry: builds and exports every venue in a list file, one per line as
        /// "scenePath|mic|drums|scale|hidePattern|flags" (all but the scene optional; flags is a comma list of
        /// "reparent" and "light"). Mic and drums are an
        /// object name, a name pattern with * wildcards, or "@x,y,z" floor coordinates.
        /// Args: -pilotList C:\list.txt -pilotOut C:\outdir
        /// </summary>
        public static void RunAll()
        {
            var args = Environment.GetCommandLineArgs();
            string list = args[Array.IndexOf(args, "-pilotList") + 1];
            string outDir = args[Array.IndexOf(args, "-pilotOut") + 1];
            Directory.CreateDirectory(Path.Combine(outDir, "shots"));

            var report = new List<string>();
            foreach (var line in File.ReadAllLines(list).Where(l => l.Trim().Length > 0 && !l.StartsWith("#")))
            {
                var f = line.Split('|').Select(s => s.Trim()).ToArray();
                string Field(int i) => i < f.Length && f[i].Length > 0 ? f[i] : null;
                string name = Path.GetFileNameWithoutExtension(f[0]) + "_Band";
                try
                {
                    float? scale = Field(3) is { } s ? float.Parse(s, System.Globalization.CultureInfo.InvariantCulture) : null;
                    var flags = (Field(5) ?? "").Split(',');
                    var (venue, info) = Build(f[0], Field(1), Field(2), scale, Field(4), flags.Contains("reparent"), flags.Contains("light"));
                    string export = Path.Combine(outDir, name + ".yarground");
                    BackgroundHelper.ExportBackground(venue, export, name, "Punapple / AXL",
                        "Guitar Hero venue port with AXL band, crowd and cameras", null, false);

                    // Export reloads the scene; render from the saved copy.
                    var scene = EditorSceneManager.OpenScene(f[0].Replace(".unity", "_Band.unity"), OpenSceneMode.Single);
                    RenderCues(FindVenue(scene), Path.Combine(outDir, "shots"), name, CHECK_SHOTS);
                    report.Add($"OK      {name}: {info} exported={File.Exists(export)}");
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    report.Add($"FAILED  {name}: {e.Message}");
                }
            }

            File.WriteAllLines(Path.Combine(outDir, "build_report.txt"), report);
            EditorApplication.Exit(0);
        }

        /// <summary>Builds "&lt;source&gt;_Band.unity"; returns its venue root and a placement summary.</summary>
        public static (GameObject venue, string info) Build(string sourcePath, string micName, string drumsName,
            float? scaleOverride, string hidePattern = null, bool reparent = false, bool addLights = false)
        {
            string targetPath = sourcePath.Replace(".unity", "_Band.unity");
            AssetDatabase.DeleteAsset(targetPath);
            if (!AssetDatabase.CopyAsset(sourcePath, targetPath))
            {
                throw new Exception($"Could not copy {sourcePath}");
            }

            var target = EditorSceneManager.OpenScene(targetPath, OpenSceneMode.Single);
            var venue = FindVenue(target);

            // Some ports left their geometry beside the venue root, so it would not be exported.
            if (reparent)
            {
                foreach (var root in target.GetRootGameObjects())
                {
                    if (root != venue && root.GetComponentInChildren<Renderer>(true) != null)
                    {
                        root.transform.SetParent(venue.transform, true);
                    }
                }
            }

            // Venue cameras only draw the Venue layer; some ports left their meshes on Default.
            int venueLayer = LayerMask.NameToLayer("Venue");
            foreach (var r in venue.GetComponentsInChildren<Renderer>(true).Where(r => r.gameObject.layer == 0))
            {
                r.gameObject.layer = venueLayer;
            }

            // Venue anchors, worked out before the band is added.
            var oldCamera = venue.GetComponentsInChildren<Camera>(true).FirstOrDefault()
                ?? target.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Camera>(true)).FirstOrDefault();
            Vector3 micPos, drumPos = Vector3.zero;
            bool hasMic = micName != null, hasDrums = drumsName != null;
            var colliders = AddTempColliders(venue);
            try
            {
                // Anchors that are not found fall back: no kit means facing the camera, no mic means the camera's view.
                var drumPoints = hasDrums ? TryResolveAnchor(venue, drumsName) : null;
                hasDrums = drumPoints != null;
                if (hasDrums) drumPos = drumPoints[0];

                var micPoints = hasMic ? TryResolveAnchor(venue, micName) : null;
                hasMic = micPoints != null;
                if (hasMic)
                {
                    // With several stands (GH3 has a drummer's mic too), the singer's is the one furthest from the kit.
                    micPos = hasDrums ? micPoints.OrderByDescending(p => Flat(p - drumPos).sqrMagnitude).First() : micPoints[0];
                }
                else
                {
                    micPos = StagePointFromCamera(oldCamera != null ? oldCamera.transform
                        : throw new Exception("no microphone and no camera to place the band from"));
                }
            }
            finally
            {
                foreach (var c in colliders) Object.DestroyImmediate(c);
            }

            // The venue's own cameras are removed: CameraManager can fall back to any camera under the venue,
            // and one without a VenueCamera renders nothing (a black screen).
            Vector3 oldCamPos = oldCamera != null ? oldCamera.transform.position : Vector3.zero;
            foreach (var cam in venue.GetComponentsInChildren<Camera>(true))
            {
                var instance = PrefabUtility.GetOutermostPrefabInstanceRoot(cam.gameObject);
                if (instance != null)
                {
                    PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                }
                // Reverse order removes dependents (URP camera data, brains) before the Camera itself.
                foreach (var c in cam.GetComponents<Component>().Where(c => c != null && c is not Transform).Reverse())
                {
                    Object.DestroyImmediate(c);
                }
            }
            foreach (var b in venue.GetComponentsInChildren<Behaviour>(true)
                .Where(b => b != null && b.GetType().FullName!.StartsWith("Cinemachine")))
            {
                b.enabled = false;
            }
            foreach (var spec in new[] { micName, drumsName, hidePattern }.Where(s => s != null && !s.StartsWith("@")))
            {
                foreach (var t in Match(venue, spec).Where(t => t.GetComponentInChildren<Renderer>(true) != null))
                {
                    t.gameObject.SetActive(false);
                }
            }

            var venueColliders = AddTempColliders(venue);
            var festival = EditorSceneManager.OpenScene(FESTIVAL_SCENE, OpenSceneMode.Additive);
            var festVenue = FindVenue(festival);
            var parts = new[] { "Camera Manager", "Cinemachine", "Stage/Band", "Stage/Crowd", "Stage/Particles" }
                .Select(p => festVenue.transform.Find(p) ?? throw new Exception($"Festival has no {p}"))
                .ToList();
            Vector3 festSing = parts[2].Find("singpos").position;
            Vector3 festDrum = parts[2].Find("drumpos").position;
            Vector3 festFront = Flat(festSing - festDrum);

            // Instantiate everything under one temporary parent so references between the
            // parts (vcam targets, character manager links) point at the copies.
            var bundle = new GameObject("PilotBundle");
            SceneManager.MoveGameObjectToScene(bundle, festival);
            foreach (var part in parts)
            {
                part.SetParent(bundle.transform, true);
            }
            // The chart-driven lights are spread around Festival (the performer spotlights hang off its model).
            var stageLights = new GameObject("Stage Lights");
            SceneManager.MoveGameObjectToScene(stageLights, festival);
            stageLights.transform.SetParent(bundle.transform, false);
            foreach (var light in festVenue.GetComponentsInChildren<VenueLight>())
            {
                light.transform.SetParent(stageLights.transform, true);
            }
            var clone = Object.Instantiate(bundle);
            SceneManager.MoveGameObjectToScene(clone, target);
            EditorSceneManager.CloseScene(festival, true); // discards the reparenting

            // Without a drum kit, the band faces the venue's original camera.
            Vector3 venueFront = hasDrums
                ? Flat(micPos - drumPos)
                : Flat(oldCamPos - micPos).normalized * festFront.magnitude;
            var rot = Quaternion.AngleAxis(Vector3.SignedAngle(festFront, venueFront, Vector3.up), Vector3.up);

            // Smaller stages pull the band members and cameras in towards the singer (horizontally only;
            // characters keep their size). Cameras widen their field of view to keep the same framing.
            float scale = scaleOverride ?? Mathf.Clamp(venueFront.magnitude / festFront.magnitude, 0.5f, 1.6f);

            foreach (var child in clone.transform.Cast<Transform>().ToList())
            {
                child.position = rot * (child.position - festSing) + micPos;
                child.rotation = rot * child.rotation;

                // Band positions and camera rigs are pulled in about the singer; the crowd keeps its spacing.
                if (child.name.StartsWith("Stage Lights"))
                {
                    PlaceStageLights(child, micPos, scale);
                }
                else if (child.name.StartsWith("Band") || child.name.StartsWith("Camera Manager") || child.name.StartsWith("Particles"))
                {
                    foreach (Transform m in child)
                    {
                        m.position = micPos + Flat(m.position - micPos) * scale + Vector3.up * (m.position.y - micPos.y);
                    }
                }
                child.SetParent(venue.transform, true);
                child.name = child.name.Replace("(Clone)", "");
            }
            Object.DestroyImmediate(clone);

            if (!Mathf.Approximately(scale, 1f))
            {
                foreach (var cam in venue.GetComponentsInChildren<Camera>(true))
                {
                    cam.fieldOfView = WidenFov(cam.fieldOfView, scale);
                }
                foreach (var behaviour in venue.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (behaviour == null) continue;
                    var so = new SerializedObject(behaviour);
                    var fov = so.FindProperty("m_Lens.FieldOfView");
                    if (fov == null) continue;
                    fov.floatValue = WidenFov(fov.floatValue, scale);
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
            }

            // Some band animators only animate while Unity thinks they are on screen, which froze them mid-shot.
            var band = venue.transform.Find("Band");
            foreach (var animator in band.GetComponentsInChildren<Animator>(true))
            {
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            }

            Vector3 bandCentre = band.Cast<Transform>().Aggregate(Vector3.zero, (sum, t) => sum + t.position) / band.childCount
                + Vector3.up * 1.2f;
            PullCamerasInsideWalls(venue, venueColliders, bandCentre);
            foreach (var c in venueColliders) Object.DestroyImmediate(c);

            if (addLights)
            {
                // Steady fill for venues whose own lights barely reach the stage: a soft moonlight and a spot on the band.
                var moon = new GameObject("Pilot Moonlight").AddComponent<Light>();
                moon.type = LightType.Directional;
                moon.color = new Color(0.75f, 0.8f, 1f);
                moon.intensity = 0.8f;
                moon.transform.rotation = Quaternion.LookRotation(-venueFront.normalized * 0.64f + Vector3.down * 0.77f); // 50° down, from the audience
                var spot = new GameObject("Pilot Stage Spot").AddComponent<Light>();
                spot.type = LightType.Spot;
                spot.color = new Color(1f, 0.95f, 0.85f);
                spot.intensity = 20f;
                spot.range = 30f;
                spot.spotAngle = 80f;
                spot.transform.position = bandCentre + Vector3.up * 7f + venueFront.normalized * 3f;
                spot.transform.LookAt(bandCentre);
                foreach (var light in new[] { moon, spot })
                {
                    light.gameObject.layer = venueLayer;
                    light.transform.SetParent(venue.transform, true);
                }
            }

            WirePostProcessing(venue, targetPath);

            // The managers look for cameras/characters/stage effects under the venue root.
            foreach (var behaviour in venue.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour == null) continue;
                var so = new SerializedObject(behaviour);
                var prop = so.FindProperty("_venue");
                if (prop != null && prop.propertyType == SerializedPropertyType.ObjectReference)
                {
                    prop.objectReferenceValue = venue;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
            }

            EditorSceneManager.SaveScene(target);
            string anchors = hasMic ? (hasDrums ? "mic+drums" : "mic") : "camera";
            string info = $"anchors={anchors} singer={micPos} scale={scale:0.00} yaw={rot.eulerAngles.y:0}";
            Debug.Log($"[VenuePilot] {targetPath}: {info}");
            return (venue, info);
        }

        /// <summary>
        /// Batch helper for checking placement: renders every VenueCamera in a scene to PNGs.
        /// Args: -pilotScene Assets/...unity -pilotShots C:\outdir
        /// </summary>
        public static void RenderShots()
        {
            var args = Environment.GetCommandLineArgs();
            string scene = args[Array.IndexOf(args, "-pilotScene") + 1];
            string dir = args[Array.IndexOf(args, "-pilotShots") + 1];
            var opened = EditorSceneManager.OpenScene(scene, OpenSceneMode.Single);
            RenderCues(FindVenue(opened), dir, Path.GetFileNameWithoutExtension(scene), CHECK_SHOTS);
            EditorApplication.Exit(0);
        }

        /// <summary>Batch diagnostic: logs root objects and stage-related names for scenes in -pilotList.</summary>
        public static void Probe()
        {
            var args = Environment.GetCommandLineArgs();
            foreach (var line in File.ReadAllLines(args[Array.IndexOf(args, "-pilotList") + 1]))
            {
                var scene = EditorSceneManager.OpenScene(line.Split('|')[0].Trim(), OpenSceneMode.Single);
                foreach (var root in scene.GetRootGameObjects())
                {
                    Debug.Log($"[Probe] {scene.name} ROOT {root.name} renderers={root.GetComponentsInChildren<Renderer>(true).Length} " +
                        $"bounds={Bounds(root)}");
                }
                foreach (var t in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true))
                    .Where(t => System.Text.RegularExpressions.Regex.IsMatch(t.name, "drum|mic|kit|stage|cam", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
                {
                    Debug.Log($"[Probe] {scene.name} NAME {t.name} pos={t.position} bounds={Bounds(t.gameObject)}");
                }
            }
            EditorApplication.Exit(0);

            static string Bounds(GameObject g)
            {
                var r = g.GetComponentsInChildren<Renderer>(true);
                if (r.Length == 0) return "-";
                var b = r[0].bounds;
                foreach (var x in r) b.Encapsulate(x.bounds);
                return $"c{b.center} s{b.size}";
            }
        }

        /// <summary>
        /// Renders the shots under three typical chart lighting cues, as LightManager would set them, with only
        /// what ships in the venue file (no scene ambient light, nothing outside the venue root).
        /// </summary>
        private static void RenderCues(GameObject venue, string dir, string prefix, string[] only)
        {
            foreach (var root in venue.scene.GetRootGameObjects().Where(r => r != venue)) root.SetActive(false);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = Color.black;

            var lights = venue.GetComponentsInChildren<VenueLight>()
                .Select(v => (venueLight: v, light: v.GetComponent<Light>()))
                .Select(l => (l.venueLight, l.light, l.light.color, l.light.intensity)).ToList();
            foreach (string cue in new[] { "default", "chorus", "spotlight" })
            {
                foreach (var (v, light, color, intensity) in lights)
                {
                    bool outer = v.Location is VenueLightLocation.Left or VenueLightLocation.Right or VenueLightLocation.Crowd;
                    (light.color, light.intensity) = cue switch
                    {
                        _ when v.IsSpotlight => (color, cue == "spotlight" ? intensity : 0f),
                        "default"            => (color, intensity),
                        "chorus"             => (outer ? new Color(0f, 0.3f, 1f) : new Color(1f, 0.42f, 0f), intensity),
                        _ when v.Location == VenueLightLocation.Front  => (Color.cyan, intensity),
                        _ when v.Location == VenueLightLocation.Center => (Color.white, intensity * 0.1f),
                        _                    => (color, 0f)
                    };
                }
                RenderShots(venue, dir, $"{prefix}__{cue}", only);
            }
        }

        private static void RenderShots(GameObject venue, string dir, string prefix, string[] only)
        {
            Directory.CreateDirectory(dir);
            var rt = new RenderTexture(960, 540, 24);
            var tex = new Texture2D(960, 540, TextureFormat.RGB24, false);
            foreach (var vc in venue.GetComponentsInChildren<VenueCamera>())
            {
                if (only != null && !only.Contains(vc.name)) continue;
                var cam = vc.GetComponent<Camera>();
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, 960, 540), 0, 0);
                cam.targetTexture = null;
                string file = prefix != null ? $"{prefix}__{vc.name}.png" : vc.name + ".png";
                File.WriteAllBytes(Path.Combine(dir, file), tex.EncodeToPNG());
            }
            RenderTexture.active = null;
        }

        /// <summary>
        /// Pulls each light in about the singer like the band, keeps it aimed at the same (moved) spot on
        /// stage, and scales its intensity with distance squared so the stage stays as bright as in Festival.
        /// </summary>
        private static void PlaceStageLights(Transform lights, Vector3 centre, float scale)
        {
            Vector3 Pull(Vector3 p) => centre + Flat(p - centre) * scale + Vector3.up * (p.y - centre.y);
            float aimHeight = centre.y + 1f;
            foreach (var light in lights.GetComponentsInChildren<Light>())
            {
                Vector3 from = light.transform.position, forward = light.transform.forward;
                bool aimed = light.type == LightType.Spot && forward.y < -0.05f && from.y > aimHeight;
                Vector3 aim = aimed ? from + forward * ((from.y - aimHeight) / -forward.y) : centre + Vector3.up;

                light.transform.position = Pull(from);
                Vector3 newAim = aimed ? Pull(aim) : aim;
                if (aimed) light.transform.LookAt(newAim);
                light.intensity *= (newAim - light.transform.position).sqrMagnitude / (aim - from).sqrMagnitude;
            }
        }

        /// <summary>
        /// CameraManager writes the chart's camera effects into a volume profile, so it has to be the one the
        /// venue shows. The venue gets its own copy of its profile, with any effect it lacks (or has switched
        /// off) taken from Festival's profile; its look is otherwise unchanged.
        /// </summary>
        private static void WirePostProcessing(GameObject venue, string scenePath)
        {
            var manager = new SerializedObject(venue.GetComponentInChildren<CameraManager>(true));
            var profileProp = manager.FindProperty("_profile");
            var festivalProfile = (VolumeProfile) profileProp.objectReferenceValue;
            var volumes = venue.GetComponentsInChildren<Volume>(true);
            var source = volumes.Select(v => v.sharedProfile).FirstOrDefault(p => p != null) ?? festivalProfile;

            string path = scenePath.Replace(".unity", "_Profile.asset");
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(source), path);
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);

            var used = new[]
            {
                typeof(Bloom), typeof(FilmGrain), typeof(ColorAdjustments), typeof(ChromaticAberration), typeof(ColorCurves),
                typeof(ChannelMixer), typeof(MirrorComponent), typeof(PosterizeComponent), typeof(ScanlineComponent),
                typeof(SlowFPSComponent), typeof(TrailsComponent)
            };
            foreach (var type in used)
            {
                var own = profile.components.FirstOrDefault(c => c != null && c.GetType() == type);
                if (own != null && own.active) continue;
                var template = festivalProfile.components.FirstOrDefault(c => c != null && c.GetType() == type);
                if (template == null) continue;
                if (own != null)
                {
                    profile.components.Remove(own);
                    Object.DestroyImmediate(own, true);
                }
                var copy = Object.Instantiate(template);
                copy.name = type.Name;
                copy.active = true;
                AssetDatabase.AddObjectToAsset(copy, profile);
                profile.components.Add(copy);
            }
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();

            profileProp.objectReferenceValue = profile;
            manager.ApplyModifiedPropertiesWithoutUndo();
            foreach (var volume in volumes) volume.sharedProfile = profile;
        }

        // Mesh colliders on all visible venue meshes so anchors can be found by raycasting; removed before saving.
        /// <summary>
        /// Moves camera rigs whose view of the band is blocked by a wall (the far rigs sit outside most
        /// smaller venues) to just in front of it, widening the field of view to keep the framing.
        /// </summary>
        private static void PullCamerasInsideWalls(GameObject venue, List<MeshCollider> venueColliders, Vector3 bandCentre)
        {
            // From outside, a wall's outer face is its back face.
            bool hitBackfaces = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            Physics.SyncTransforms();
            var rigs = venue.transform.Find("Camera Manager");
            foreach (var vc in rigs.GetComponentsInChildren<VenueCamera>(true))
            {
                var cam = vc.GetComponent<Camera>();
                var rig = vc.transform;
                while (rig.parent != rigs) rig = rig.parent;

                Vector3 from = cam.transform.position, forward = cam.transform.forward;
                float distance = Vector3.Dot(bandCentre - from, forward);
                if (distance < 3f) continue;

                // Only large surfaces count as walls; props in the way are fine.
                var walls = Physics.RaycastAll(from, forward, distance - 2f)
                    .Where(h => venueColliders.Contains(h.collider) && h.collider.bounds.size.magnitude > 4f)
                    .ToArray();
                if (walls.Length == 0) continue;

                float move = walls.Max(h => h.distance) + 0.3f;
                rig.position += forward * move;
                float scale = (distance - move) / distance;
                cam.fieldOfView = WidenFov(cam.fieldOfView, scale);
                foreach (var behaviour in rig.GetComponentsInChildren<MonoBehaviour>(true).Where(b => b != null))
                {
                    var so = new SerializedObject(behaviour);
                    var fov = so.FindProperty("m_Lens.FieldOfView");
                    if (fov == null) continue;
                    fov.floatValue = WidenFov(fov.floatValue, scale);
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
                Debug.Log($"[VenuePilot] {vc.name}: moved {move:0.0}m in past {walls.Length} wall(s)");
            }
            Physics.queriesHitBackfaces = hitBackfaces;
        }

        private static List<MeshCollider> AddTempColliders(GameObject venue)
        {
            var colliders = venue.GetComponentsInChildren<MeshFilter>(true)
                .Where(m => m.sharedMesh != null && m.gameObject.activeInHierarchy && m.GetComponent<Collider>() == null)
                .Select(m => m.gameObject.AddComponent<MeshCollider>())
                .ToList();
            Physics.SyncTransforms();
            return colliders;
        }

        // Where the centre of the camera's view meets the floor.
        private static Vector3 StagePointFromCamera(Transform cam)
        {
            if (!Physics.Raycast(cam.position, cam.forward, out var hit, 1000f))
            {
                throw new Exception("the original camera does not look at any geometry");
            }

            // The view centre may land on a back wall; step back towards the camera and drop to the floor.
            var back = Flat(cam.position - hit.point).normalized * 0.5f;
            return Physics.Raycast(hit.point + back + Vector3.up * 0.5f, Vector3.down, out var floor, 20f)
                ? floor.point
                : hit.point;
        }

        // Floor points for an anchor spec: "@x,y,z", an exact name, or a * wildcard pattern.
        private static List<Vector3> ResolveAnchor(GameObject venue, string spec)
        {
            if (spec.StartsWith("@"))
            {
                // Rough coordinates are snapped down onto the floor below them.
                var v = spec[1..].Split(',').Select(s => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                var p = new Vector3(v[0], v[1], v[2]);
                return new List<Vector3> { Physics.Raycast(p + Vector3.up * 2f, Vector3.down, out var hit, 10f) ? hit.point : p };
            }

            var found = Match(venue, spec).Select(FloorPoint).ToList();
            return found.Count > 0 ? found : throw new Exception($"No object matching {spec}");
        }

        private static List<Vector3> TryResolveAnchor(GameObject venue, string spec)
        {
            try
            {
                return ResolveAnchor(venue, spec);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[VenuePilot] {e.Message}; falling back");
                return null;
            }
        }

        private static IEnumerable<Transform> Match(GameObject venue, string spec)
        {
            var regex = new System.Text.RegularExpressions.Regex(
                "^" + System.Text.RegularExpressions.Regex.Escape(spec).Replace("\\*", ".*") + "$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return venue.GetComponentsInChildren<Transform>(true).Where(t => regex.IsMatch(t.name));
        }

        private static GameObject FindVenue(Scene scene) =>
            scene.GetRootGameObjects().Select(g => g.GetComponentInChildren<BundleBackgroundManager>(true))
                .FirstOrDefault(m => m != null)?.gameObject ?? throw new Exception($"{scene.name} has no venue root");

        // Centre of the object's renderers at floor level; for bare transforms (mic stand bones), the floor below.
        private static Vector3 FloorPoint(Transform t)
        {
            var renderers = t.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
            {
                return Physics.Raycast(t.position + Vector3.up * 0.1f, Vector3.down, out var hit, 20f) ? hit.point : t.position;
            }
            var b = renderers[0].bounds;
            foreach (var r in renderers) b.Encapsulate(r.bounds);
            return new Vector3(b.center.x, b.min.y, b.center.z);
        }

        private static Vector3 Flat(Vector3 v) => new(v.x, 0, v.z);

        // Field of view that keeps a subject the same size on screen when the camera is `scale` times as far.
        private static float WidenFov(float fov, float scale) =>
            Mathf.Min(80f, 2f * Mathf.Rad2Deg * Mathf.Atan(Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad) / scale));
    }
}
