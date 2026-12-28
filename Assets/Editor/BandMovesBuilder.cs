using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using YARG.Venue;
using YARG.Venue.Characters;
using YARG.Venue.Characters.Rigging;

namespace YARG.Editor
{
    /// <summary>
    /// Turns the output of Tools/band/moves.py into the moves in Resources/Band, by posing a converted character of the same
    /// game with it. See docs/converted-characters.md.
    /// <code>-executeMethod YARG.Editor.BandMovesBuilder.Build -poses folder -model WOR_axel_1.yargchar</code>
    /// </summary>
    public static class BandMovesBuilder
    {
        private const string OUTPUT = "Assets/Resources/Band";
        private const int SOURCE_FRAME_RATE = 30, NAMES_LENGTH = 2048;

        private static Quaternion        _hipsInTPose, _headInTPose, _guitarTurn;
        private static Vector3           _guitarPlace;
        private static Vector3           _mouth; // seen from the head
        private static HandCalibration[] _hands; // left and right

        private static string Argument(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            return args[Array.IndexOf(args, name) + 1];
        }

        public static void Build()
        {
            string poses = Argument("-poses");
            var bundles = new List<AssetBundle>();
            var prefab = CharacterPrefabLoader.Load(Argument("-model"), bundles).Prefab;
            var instance = UnityEngine.Object.Instantiate(prefab);
            var animator = instance.GetComponent<Animator>();
            animator.enabled = false;
            var bones = new Dictionary<string, Transform>(StringComparer.OrdinalIgnoreCase);
            foreach (var bone in instance.GetComponentsInChildren<Transform>()) bones.TryAdd(bone.name, bone);

            const string LIST = "Tools/band/moves.txt";
            Directory.CreateDirectory($"{OUTPUT}/Moves");
            File.Copy(LIST, $"{OUTPUT}/moves.txt", true);
            _hipsInTPose = Quaternion.Inverse(instance.transform.rotation) * bones["bone_pelvis"].rotation;
            _headInTPose = Quaternion.Inverse(instance.transform.rotation) * bones["bone_head"].rotation;
            _mouth = bones["bone_head"].InverseTransformPoint((bones["bone_lip_lower_mid"].position +
                bones["bone_lip_upper_mid"].position) / 2f);
            Debug.Log($"MOVES mouth {_mouth.ToString("F3")}");
            _hands = new[] { HandAxisCalibration.Capture(animator, true), HandAxisCalibration.Capture(animator, false) };
            var handler = new HumanPoseHandler(animator.avatar, instance.transform);
            var moves = BandMove.Parse(File.ReadAllText(LIST));
            (_guitarPlace, _guitarTurn) = GuitarAtRest($"{poses}/{moves.First(m => m.ForKind == BandMove.Kind.GuitarWait).Name}.pose");
            float worst = 0f;
            foreach (var move in moves)
            {
                worst = Mathf.Max(worst, Convert($"{poses}/{move.Name}.pose", $"{OUTPUT}/Moves/{move.Name}.bytes", handler, bones,
                    animator.humanScale, move.IsForSinger));
            }

            Debug.Log($"MOVES {moves.Length}, largest value {worst}");
            foreach (var bundle in bundles) bundle.Unload(true);
            AssetDatabase.Refresh();
            EditorApplication.Exit(0);
        }

        private static (float[][] Frames, string[] Bones) Read(string path)
        {
            using var reader = new BinaryReader(File.OpenRead(path));
            int bones = reader.ReadInt32(), frames = reader.ReadInt32();
            var names = new string(reader.ReadChars(NAMES_LENGTH)).Trim().Split('\n');
            var values = new float[(reader.BaseStream.Length - reader.BaseStream.Position) / 4 / frames];
            return (Enumerable.Range(0, frames).Select(_ => values.Select(_ => reader.ReadSingle()).ToArray()).ToArray(), names);
        }

        private static Vector3 Place(float[] frame, int at) => new(frame[at], frame[at + 1], frame[at + 2]);

        private static Quaternion Turn(float[] frame, int at) =>
            new Quaternion(frame[at], frame[at + 1], frame[at + 2], frame[at + 3]).normalized;

        private static (Vector3, Quaternion) GuitarAtRest(string path)
        {
            var frame = Read(path).Frames[0];
            return (Place(frame, frame.Length - 7), Turn(frame, frame.Length - 4));
        }

        private static float Convert(string from, string to, HumanPoseHandler handler, Dictionary<string, Transform> bones,
            float scale, bool isSinger)
        {
            var (frames, names) = Read(from);
            int[] muscles = BandMove.GetMuscles(isSinger);
            int held = names.Length * 4 + 6; // where the guitar or microphone is in a frame
            var pose = new HumanPose();
            var values = new List<float>();
            var lastBody = Quaternion.identity;
            var lastHeld = Quaternion.identity;
            int count = (frames.Length - 1) * BandMove.FRAME_RATE / SOURCE_FRAME_RATE + 1;
            for (int i = 0; i < count; i++)
            {
                float at = (float) i * SOURCE_FRAME_RATE / BandMove.FRAME_RATE;
                float[] a = frames[(int) at], b = frames[Math.Min((int) at + 1, frames.Length - 1)];
                for (int j = 0; j < names.Length; j++)
                {
                    bones[names[j]].localRotation = Quaternion.Slerp(Turn(a, j * 4), Turn(b, j * 4), at % 1f);
                }

                for (int j = 0; j < 2; j++)
                {
                    int start = names.Length * 4 + j * 3;
                    bones[names[j]].localPosition = Vector3.Lerp(Place(a, start), Place(b, start), at % 1f);
                }

                handler.GetHumanPose(ref pose);
                values.AddRange(muscles.Select(muscle => pose.muscles[muscle]));
                Add(pose.bodyPosition, Closest(pose.bodyRotation, ref lastBody));

                if (isSinger)
                {
                    // The microphone's x points down here and the game's z up
                    int side = (int) a[held];
                    var hand = bones[side == 1 ? "bone_palm_r" : "bone_palm_l"];
                    var head = bones["bone_head"];
                    var toCanonical = _hands[side].CanonicalToBoneOffset;
                    Add(toCanonical * Place(a, held + 1) / _hands[side].PalmLength,
                        Closest(toCanonical * Turn(a, held + 4) * Quaternion.LookRotation(Vector3.left), ref lastHeld));
                    var wrist = hand.position - head.position + ToMouth(head, hand.TransformPoint(Place(a, held + 1)));
                    wrist = _headInTPose * Quaternion.Inverse(head.rotation) * wrist / scale;
                    values.AddRange(new[] { wrist.x, wrist.y, wrist.z, side });
                    continue;
                }

                // From where the guitar is at rest to where it is now
                var turn = Quaternion.Slerp(Turn(a, held + 3), Turn(b, held + 3), at % 1f) * Quaternion.Inverse(_guitarTurn);
                var place = Vector3.Lerp(Place(a, held), Place(b, held), at % 1f) - turn * _guitarPlace;
                Add(_hipsInTPose * place / scale,
                    Closest(_hipsInTPose * turn * Quaternion.Inverse(_hipsInTPose), ref lastHeld));
            }

            var data = new byte[values.Count * 2];
            Buffer.BlockCopy(values.Select(value => (short) Mathf.Clamp(value / BandMove.STEP, short.MinValue, short.MaxValue))
                .ToArray(), 0, data, 0, data.Length);
            File.WriteAllBytes(to, data);
            return values.Max(Mathf.Abs);

            void Add(Vector3 place, Quaternion turn) =>
                values.AddRange(new[] { place.x, place.y, place.z, turn.x, turn.y, turn.z, turn.w });
        }

        /// <summary>
        /// How far to move the microphone. The captured singers held it well away from their mouths, which looks as if they
        /// don't sing into it. It stays where it is when it is lowered.
        /// </summary>
        private static Vector3 ToMouth(Transform head, Vector3 microphone)
        {
            const float SINGING = 0.13f, NEAR = 0.36f, LOWERED = 0.5f; // from the middle of the microphone, in metres
            var way = head.TransformPoint(_mouth) - microphone;
            float share = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(NEAR, LOWERED, way.magnitude));
            return way.normalized * (Mathf.Max(way.magnitude - SINGING, 0f) * share);
        }

        /// <summary>The same rotation, written so that values in between can be taken.</summary>
        private static Quaternion Closest(Quaternion turn, ref Quaternion last)
        {
            if (Quaternion.Dot(turn, last) < 0f) turn = new Quaternion(-turn.x, -turn.y, -turn.z, -turn.w);
            return last = turn;
        }
    }
}
