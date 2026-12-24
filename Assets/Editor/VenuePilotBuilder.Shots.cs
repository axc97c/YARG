using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using YARG.Venue.VenueCamera;
using static YARG.Core.Chart.CameraCutEvent;
using Object = UnityEngine.Object;
using VenueCamera = YARG.Venue.VenueCamera.VenueCamera;

namespace YARG.Editor
{
    // The camera shots of the original game, next to the band's own.
    public static partial class VenuePilotBuilder
    {
        private const float SHOT_STEP = 0.25f; // seconds between the keys of a move
        private const float LEAST_QUALITY = 0.6f; // shots with a worse view of the band are left out

        [Serializable]
        private class ShotList
        {
            public Shot[] shots;
        }

        [Serializable]
        private class Shot
        {
            public string name, target, subject;
            public ShotKey[] keys;
        }

        [Serializable]
        private class ShotKey
        {
            public float time, fov, height;
            public float[] position, forward, up, offset;
        }

        /// <summary>
        /// Adds the shots in the venue.json beside the scene, if there are any. Those that follow a performer are aimed
        /// at where that performer stands here.
        /// </summary>
        /// <param name="soles">Height of each member's origin above the floor.</param>
        private static void AddShots(GameObject venue, string folder, Dictionary<string, float> soles)
        {
            string file = $"{folder}/venue.json";
            var shots = File.Exists(file) ? JsonUtility.FromJson<ShotList>(File.ReadAllText(file)).shots : null;
            var bandRoot = venue.transform.Find("Band");
            var band = MEMBERS.Select(m => bandRoot.Find(m)).ToArray();
            if (shots == null || shots.Length == 0)
            {
                LeaveOutBadRigs(venue, band);
                return;
            }
            Vector3 middle = band.Aggregate(Vector3.zero, (sum, m) => sum + m.position) / band.Length;
            Vector3 front = Flat(band[0].position - band[1].position);
            var original = venue.GetComponentInChildren<VenueCamera>(true).gameObject;
            var parent = new GameObject("Original Shots").transform;
            parent.SetParent(venue.transform, false);
            var clips = new List<Object>();
            int kept = 0;
            foreach (var shot in shots)
            {
                string member = shot.target switch
                {
                    "Guitarist" => "guitarpos", "Bassist" => "basspos", "Drummer" => "drumpos", "Vocalist" => "singpos", _ => null
                };
                var target = member != null ? bandRoot.Find(member) : null;
                (Vector3, Quaternion, float) Pose(float time)
                {
                    int next = Array.FindIndex(shot.keys, k => k.time > time);
                    var b = shot.keys[next < 0 ? shot.keys.Length - 1 : next];
                    var a = next > 0 ? shot.keys[next - 1] : b;
                    float t = a == b ? 0f : Mathf.SmoothStep(0f, 1f, (time - a.time) / (b.time - a.time));
                    Vector3 Mix(Func<ShotKey, float[]> of) => Vector3.Lerp(Vector(of(a)), Vector(of(b)), t);
                    Vector3 eye = Mix(k => k.position);
                    float fov = Mathf.Lerp(a.fov, b.fov, t);
                    if (target == null) return (eye, Quaternion.LookRotation(Mix(k => k.forward), Mix(k => k.up)), fov);
                    Vector3 point = target.position + Vector3.up * (Mathf.Lerp(a.height, b.height, t) - soles[member]);
                    return (eye, Aim(point - eye, fov, Mathf.Lerp(a.offset[0], b.offset[0], t), Mathf.Lerp(a.offset[1], b.offset[1], t)), fov);
                }

                var go = Object.Instantiate(original, parent);
                go.name = $"{shot.subject} Shot {shot.name}";
                var camera = go.GetComponent<Camera>();
                Vector3 start;
                (start, camera.transform.rotation, camera.fieldOfView) = Pose(0f);
                camera.transform.position = start;

                var rig = ShotRig(camera, Move(shot, Pose), band);
                float distance = Vector3.Distance(start, rig.Members.Length > 0 ? rig.Target : middle);
                float quality = rig.Members.Length > 0 && !Obstructed(rig) ? WorstQuality(rig, band) : 0f;
                Debug.Log($"[Place] {venue.scene.name} shot {go.name}: quality={quality:0.00} members={rig.Members.Length}{(quality < LEAST_QUALITY ? " left out" : "")}");
                if (quality < LEAST_QUALITY)
                {
                    Object.DestroyImmediate(go);
                    continue;
                }

                kept++;
                if (rig.Clip != null)
                {
                    clips.Add(rig.Clip);
                    var animation = go.AddComponent<Animation>();
                    animation.clip = rig.Clip;
                    animation.AddClip(rig.Clip, rig.Clip.name);
                }
                bool behind = Vector3.Dot(start - middle, front) < 0f, far = distance > 9f;
                var settings = go.GetComponent<VenueCamera>();
                settings.CameraDistance = far ? CameraManager.CameraDistance.Far : CameraManager.CameraDistance.Near;
                settings.CameraOrientation = behind ? CameraManager.CameraOrientation.Behind : CameraManager.CameraOrientation.Front;
                (settings.CameraLocation, settings.CameraCutSubjects) = shot.subject switch
                {
                    "Guitar" => One(CameraManager.CameraLocation.Guitar, CameraCutSubject.Guitar, CameraCutSubject.GuitarBehind, CameraCutSubject.GuitarCloseup),
                    "Bass" => One(CameraManager.CameraLocation.Bass, CameraCutSubject.Bass, CameraCutSubject.BassBehind, CameraCutSubject.BassCloseup),
                    "Drums" => One(CameraManager.CameraLocation.Drums, CameraCutSubject.Drums, CameraCutSubject.DrumsBehind, CameraCutSubject.DrumsCloseupHead),
                    "Vocals" => One(CameraManager.CameraLocation.Vocals, CameraCutSubject.Vocals, CameraCutSubject.VocalsBehind, CameraCutSubject.VocalsCloseup),
                    _ when behind => (CameraManager.CameraLocation.Behind, new() { CameraCutSubject.AllBehind, CameraCutSubject.BehindNoDrum }),
                    _ when far => (CameraManager.CameraLocation.Stage, new() { CameraCutSubject.Stage, CameraCutSubject.AllFar }),
                    _ => (CameraManager.CameraLocation.Stage, new() { CameraCutSubject.Stage, CameraCutSubject.AllNear, CameraCutSubject.NearNoDrum })
                };
                (CameraManager.CameraLocation, List<CameraCutSubject>) One(CameraManager.CameraLocation location,
                    CameraCutSubject normal, CameraCutSubject back, CameraCutSubject closeup) =>
                    (location, new() { rig.Closeup ? closeup : behind ? back : normal });
            }
            if (clips.Count > 0) NeversoftVenueImporter.SaveAll($"{folder}/Shots.asset", clips.ToArray());
            Debug.Log($"[Place] {venue.scene.name} original shots: {kept} of {shots.Length} kept");
            LeaveOutBadRigs(venue, band);
        }

        /// <summary>
        /// Removes Festival's cameras that have no good place in this venue, as in a small room, or no crowd to show.
        /// The game starts with a camera of the stage, so one of those always stays.
        /// </summary>
        private static void LeaveOutBadRigs(GameObject venue, Transform[] band)
        {
            // Without other shots to take over, only the cameras that show next to nothing go.
            bool others = venue.transform.Find("Original Shots") != null;
            foreach (var rig in FindRigs(venue))
            {
                bool SeesPerson(Vector3 feet)
                {
                    Vector3 eye = rig.Camera.transform.position, head = feet + Vector3.up * 1.5f, view = rig.Camera.WorldToViewportPoint(head);
                    return view.z is > 0f and < 40f && view.x is > 0f and < 1f && view.y is > 0f and < 1f && !Physics.Linecast(eye, head);
                }
                float quality = WorstQuality(rig, band);
                if (quality >= (others ? LEAST_QUALITY : 0.5f)
                    && (rig.Members.Length > 0 || (others ? _crowd.Count(SeesPerson) >= 10 : _crowd.Count > 0))) continue;
                var location = rig.Camera.GetComponent<VenueCamera>().CameraLocation;
                if (location == CameraManager.CameraLocation.Stage
                    && venue.GetComponentsInChildren<VenueCamera>(true).Count(c => c.CameraLocation == location) == 1) continue;
                Debug.Log($"[Place] {venue.scene.name} cam {rig.Name} left out: quality={quality:0.00}");
                Object.DestroyImmediate(rig.Root.gameObject);
            }
        }

        /// <summary>
        /// Whether at some point of the shot the crowd is in front of at least half of the faces it shows, or the camera
        /// is in something.
        /// </summary>
        private static bool Obstructed(Rig rig)
        {
            bool hidden = false;
            for (float t = 0f; t < 1f; t += 0.02f) // a camera can cross a whole field of people
            {
                rig.Sample(t);
                Vector3 eye = rig.Camera.transform.position;
                hidden |= rig.Members.Count(m => BehindCrowd(eye, m.position + Vector3.up * 1.5f)) * 2 >= rig.Members.Length || InSomething(rig)
                    // One performer's face can be clear while the crowd hides what the shot is aimed at.
                    || rig.Members.Length == 1 && BehindCrowd(eye, eye + rig.Camera.transform.forward * Vector3.Distance(eye, rig.Target));
            }
            rig.Sample(0f);
            return hidden;
        }

        private static IEnumerable<Rig> FindShots(GameObject venue, Transform[] band)
        {
            var shots = venue.transform.Find("Original Shots");
            if (shots == null) return Enumerable.Empty<Rig>();
            return shots.GetComponentsInChildren<Camera>(true)
                .Select(c => ShotRig(c, c.TryGetComponent<Animation>(out var animation) ? animation.clip : null, band));
        }

        private static Rig ShotRig(Camera camera, AnimationClip clip, Transform[] band)
        {
            bool InFrame(Transform m) => camera.WorldToViewportPoint(m.position + Vector3.up) is { x: > 0.02f and < 0.98f, y: > 0.02f and < 0.98f, z: > 0f };
            string subject = camera.name.Split(' ')[0];
            string single = subject switch { "Guitar" => "guitarpos", "Bass" => "basspos", "Drums" => "drumpos", "Vocals" => "singpos", _ => null };
            var rig = new Rig
            {
                Name = camera.name, Root = camera.transform, Camera = camera, Clip = clip,
                // A group shot shows those who are in the picture.
                Members = band.Where(m => single != null ? m.name == single : InFrame(m)).ToArray()
            };
            rig.Closeup = single != null
                && 2f * Vector3.Distance(camera.transform.position, rig.Target) * Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad / 2f) < 1.1f;
            return rig;
        }

        /// <summary>The shot's move, there and back again; null if it stands still.</summary>
        private static AnimationClip Move(Shot shot, Func<float, (Vector3, Quaternion, float)> pose)
        {
            float length = shot.keys[^1].time;
            if (length <= 0f) return null;
            int steps = Mathf.CeilToInt(length / SHOT_STEP);
            var poses = Enumerable.Range(0, steps + 1).Select(i => (time: length * i / steps, pose: pose(length * i / steps))).ToArray();
            if (poses.All(p => p.pose.Equals(poses[0].pose))) return null;

            var clip = new AnimationClip { name = shot.name, legacy = true, wrapMode = WrapMode.PingPong };
            void Curve(Type type, string property, Func<(Vector3 position, Quaternion rotation, float fov), float> value)
            {
                var curve = new AnimationCurve(poses.Select(p => new Keyframe(p.time, value(p.pose))).ToArray());
                for (int i = 0; i < curve.length; i++) curve.SmoothTangents(i, 0f);
                clip.SetCurve("", type, property, curve);
            }
            for (int i = 0; i < 3; i++)
            {
                int axis = i;
                Curve(typeof(Transform), "localPosition." + "xyz"[i], p => p.position[axis]);
            }
            for (int i = 0; i < 4; i++)
            {
                int axis = i;
                Curve(typeof(Transform), "localRotation." + "xyzw"[i], p => p.rotation[axis]);
            }
            Curve(typeof(Camera), "field of view", p => p.fov);
            clip.EnsureQuaternionContinuity();
            return clip;
        }

        /// <summary>The level view that has something in the given direction at a place in the picture (-1 to 1 from its middle).</summary>
        private static Quaternion Aim(Vector3 direction, float fov, float x, float y)
        {
            static (float yaw, float pitch) Angles(Vector3 v) =>
                (Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg, -Mathf.Asin(v.normalized.y) * Mathf.Rad2Deg);
            float height = Mathf.Tan(fov * Mathf.Deg2Rad / 2f);
            var local = new Vector3(x * height * 16f / 9f, y * height, 1f);
            var want = Angles(direction);
            var turn = want;
            for (int i = 0; i < 20; i++)
            {
                var now = Angles(Quaternion.Euler(turn.pitch, turn.yaw, 0f) * local);
                turn = (turn.yaw + Mathf.DeltaAngle(now.yaw, want.yaw), turn.pitch + want.pitch - now.pitch);
            }
            return Quaternion.Euler(turn.pitch, turn.yaw, 0f);
        }

        private static Vector3 Vector(float[] v) => new(v[0], v[1], v[2]);
    }
}
