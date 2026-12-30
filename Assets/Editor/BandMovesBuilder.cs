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
    /// With <c>-women</c> it makes the women's versions, from their folder and with a model of one. Moves that have no pose in
    /// the folder are left as they are, so new ones can be added without the games that the others came from.
    /// </summary>
    public static class BandMovesBuilder
    {
        private const string OUTPUT = "Assets/Resources/Band";
        private const int SOURCE_FRAME_RATE = 30, NAMES_LENGTH = 2048;

        // From the mouth to the middle of the microphone, in metres. On a stand it stays there while the head moves.
        private const float SINGING = 0.13f, SINGING_AT_STAND = 0.17f;

        /// <summary>The microphone's x points down here and the game's z up.</summary>
        private static readonly Quaternion _microphoneTurn = Quaternion.LookRotation(Vector3.left);

        private static Quaternion        _hipsInTPose, _headInTPose, _guitarTurn;
        private static Vector3           _guitarPlace, _seat; // where the hips of drummers are while they play
        private static Vector3           _mouth; // seen from the head
        private static float             _headHeight;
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
            _headHeight = instance.transform.InverseTransformPoint(bones["bone_head"].position).y;
            _mouth = bones["bone_head"].InverseTransformPoint((bones["bone_lip_lower_mid"].position +
                bones["bone_lip_upper_mid"].position) / 2f);
            Debug.Log($"MOVES mouth {_mouth.ToString("F3")}");
            _hands = new[] { HandAxisCalibration.Capture(animator, true), HandAxisCalibration.Capture(animator, false) };
            var handler = new HumanPoseHandler(animator.avatar, instance.transform);
            bool forWomen = Environment.GetCommandLineArgs().Contains("-women");
            var all = BandMove.Parse(File.ReadAllText(LIST));
            var moves = all.Where(move => !forWomen || move.ForWomen != move).Select(move => forWomen ? move.ForWomen : move)
                .Where(move => File.Exists($"{poses}/{move.Name}.pose")).ToArray();
            (_guitarPlace, _guitarTurn) = GuitarAtRest(PoseFor(BandMove.Kind.GuitarWait));
            if (!forWomen)
            {
                var (sitting, names) = Read(PoseFor(BandMove.Kind.DrumsCount));
                SetBones(bones, names, sitting[0], sitting[0], 0f);
                _seat = bones["bone_pelvis"].position;
                Debug.Log($"MOVES seat {(_seat / animator.humanScale).ToString("F3")}");
            }

            string PoseFor(BandMove.Kind kind) => $"{poses}/{all.First(move => move.ForKind == kind).Name}.pose";
            float worst = 0f;
            foreach (var move in moves)
            {
                worst = Mathf.Max(worst, Convert($"{poses}/{move.Name}.pose", $"{OUTPUT}/Moves/{move.Name}.bytes", handler, bones,
                    animator.humanScale, move));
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

        /// <summary>Poses the character between two frames.</summary>
        private static void SetBones(Dictionary<string, Transform> bones, string[] names, float[] a, float[] b, float share)
        {
            for (int i = 0; i < names.Length; i++)
            {
                bones[names[i]].localRotation = Quaternion.Slerp(Turn(a, i * 4), Turn(b, i * 4), share);
            }

            for (int i = 0; i < 2; i++)
            {
                int start = names.Length * 4 + i * 3;
                bones[names[i]].localPosition = Vector3.Lerp(Place(a, start), Place(b, start), share);
            }
        }

        private static float Convert(string from, string to, HumanPoseHandler handler, Dictionary<string, Transform> bones,
            float scale, BandMove move)
        {
            var layout = move.Values;
            var (frames, names) = Read(from);
            int held = names.Length * 4 + 6; // where the guitar or microphone is in a frame
            int stand = held + (layout.Guitar >= 0 ? 7 : 0);
            var standing = new List<Standing>();
            var pose = new HumanPose();
            var values = new List<float>();
            var lastBody = Quaternion.identity;
            var lastHeld = Quaternion.identity;
            var lastStanding = Quaternion.identity;
            int count = (frames.Length - 1) * BandMove.FRAME_RATE / SOURCE_FRAME_RATE + 1;
            for (int i = 0; i < count; i++)
            {
                float at = (float) i * SOURCE_FRAME_RATE / BandMove.FRAME_RATE;
                float[] a = frames[(int) at], b = frames[Math.Min((int) at + 1, frames.Length - 1)];
                SetBones(bones, names, a, b, at % 1f);
                handler.GetHumanPose(ref pose);
                values.AddRange(layout.Muscles.Select(muscle => pose.muscles[muscle]));
                Add(layout.Seat >= 0 ? (bones["bone_pelvis"].position - _seat) / scale : pose.bodyPosition,
                    Closest(pose.bodyRotation, ref lastBody));
                if (layout.Seat >= 0)
                {
                    values.Add(move.ForKind == BandMove.Kind.Drums ? 1f : 0f);
                    continue;
                }

                if (layout.InHand >= 0)
                {
                    int side = (int) a[held];
                    var hand = bones[side == 1 ? "bone_palm_r" : "bone_palm_l"];
                    var head = bones["bone_head"];
                    var toCanonical = _hands[side].CanonicalToBoneOffset;
                    Add(toCanonical * Place(a, held + 1) / _hands[side].PalmLength,
                        Closest(toCanonical * Turn(a, held + 4) * _microphoneTurn, ref lastHeld));
                    var (way, share) = ToMouth(head, hand.TransformPoint(Place(a, held + 1)), SINGING);
                    var wrist = hand.position - head.position + way * share;
                    wrist = _headInTPose * Quaternion.Inverse(head.rotation) * wrist / scale;
                    values.AddRange(new[] { wrist.x, wrist.y, wrist.z, side });
                    continue;
                }

                if (layout.Guitar >= 0)
                {
                    // From where the guitar is at rest to where it is now
                    var turn = Quaternion.Slerp(Turn(a, held + 3), Turn(b, held + 3), at % 1f) * Quaternion.Inverse(_guitarTurn);
                    var place = Vector3.Lerp(Place(a, held), Place(b, held), at % 1f) - turn * _guitarPlace;
                    Add(_hipsInTPose * place / scale,
                        Closest(_hipsInTPose * turn * Quaternion.Inverse(_hipsInTPose), ref lastHeld));
                }

                if (layout.Stand >= 0)
                {
                    var frame = new Standing
                    {
                        Microphone = Between(stand),
                        Turn = Closest(Turn(a, stand + 3) * _microphoneTurn, ref lastStanding),
                        Foot = Between(stand + 7),
                        Top = Between(stand + 10),
                        Wrists = new[] { bones["bone_palm_l"].position, bones["bone_palm_r"].position },
                    };
                    (frame.ToMouth, frame.Singing) = ToMouth(bones["bone_head"], frame.Microphone, SINGING_AT_STAND);
                    standing.Add(frame);
                    values.AddRange(new float[layout.Count - layout.Stand - (layout.Holds >= 0 ? 2 : 0)]);
                }

                if (layout.Stored > layout.Holds && layout.Holds >= 0)
                {
                    values.Add(Mathf.Lerp(a[^2], b[^2], at % 1f));
                    values.Add(Mathf.Lerp(a[^1], b[^1], at % 1f));
                }

                Vector3 Between(int place) => Vector3.Lerp(Place(a, place), Place(b, place), at % 1f);
            }

            if (layout.Stand >= 0)
            {
                PlaceStand(standing, values, layout, scale);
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
        /// How far to move the microphone, and how much of that. The captured singers held it well away from their mouths, which
        /// looks as if they don't sing into it. It stays where it is when it is lowered.
        /// </summary>
        private static (Vector3 Way, float Share) ToMouth(Transform head, Vector3 microphone, float distance)
        {
            const float NEAR = 0.36f, LOWERED = 0.5f; // from the middle of the microphone, in metres
            var way = head.TransformPoint(_mouth) - microphone;
            float share = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(NEAR, LOWERED, way.magnitude));
            return (way.normalized * Mathf.Max(way.magnitude - distance, 0f), share);
        }

        private class Standing
        {
            public Vector3    Microphone, Foot, Top, ToMouth;
            public Quaternion Turn;
            public Vector3[]  Wrists;
            public float      Singing;
        }

        /// <summary>
        /// Writes the values about the stand. It is moved nearer to the mouth, all through the move in the same way unless the
        /// singer carries it around. Everything is moved so that the stand is in the same place in all moves.
        /// </summary>
        private static void PlaceStand(List<Standing> frames, List<float> values, BandMove.Layout layout, float scale)
        {
            const float CARRIED = 0.5f, IN_FRONT = 0.35f, HOLDS = 0.16f, LETS_GO = 0.3f; // metres
            float travelled = Mathf.Max(Range(frame => frame.Foot.x), Range(frame => frame.Foot.z));
            var shifts = frames.Select((_, i) =>
            {
                var sum = Vector3.zero;
                float weights = 1e-6f;
                for (int j = 0; j < frames.Count; j++)
                {
                    float seconds = (float) (j - i) / BandMove.FRAME_RATE;
                    float weight = frames[j].Singing * (travelled > CARRIED ? Mathf.Exp(-seconds * seconds) : 1f);
                    sum += frames[j].ToMouth * weight;
                    weights += weight;
                }

                return sum / weights;
            }).ToArray();

            var start = new Vector3(Middle(i => frames[i].Foot.x + shifts[i].x), 0f, Middle(i => frames[i].Foot.z + shifts[i].z));
            var move = Vector3.forward * IN_FRONT - start;
            for (int i = 0; i < frames.Count; i++)
            {
                var frame = frames[i];
                int at = i * layout.Stored;
                int body = at + layout.Muscles.Length;
                values[body] += move.x / scale;
                values[body + 2] += move.z / scale;

                var shift = shifts[i] + move;
                at += layout.Stand;
                Write(at, frame.Microphone + shift - Vector3.up * _headHeight);
                (values[at + 3], values[at + 4], values[at + 5], values[at + 6]) =
                    (frame.Turn.x, frame.Turn.y, frame.Turn.z, frame.Turn.w);
                Write(at + 7, frame.Foot + new Vector3(shift.x, 0f, shift.z));
                Write(at + 10, frame.Top + shift - Vector3.up * _headHeight);
                for (int hand = 0; hand < 2 && layout.Wrists >= 0; hand++)
                {
                    var wrist = frame.Wrists[hand];
                    var pole = frame.Top - frame.Foot;
                    var nearest = frame.Foot + pole * Mathf.Clamp01(Vector3.Dot(wrist - frame.Foot, pole) / pole.sqrMagnitude);
                    float away = Mathf.Min(Vector3.Distance(wrist, nearest), Vector3.Distance(wrist, frame.Microphone));
                    int to = i * layout.Stored + layout.Wrists + hand * 4;
                    Write(to, wrist + shift - Vector3.up * _headHeight);
                    values[to + 3] = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(HOLDS, LETS_GO, away));
                }
            }

            float Range(Func<Standing, float> value) => frames.Max(value) - frames.Min(value);
            float Middle(Func<int, float> value) => Enumerable.Range(0, frames.Count).Select(value).OrderBy(x => x).ElementAt(frames.Count / 2);
            void Write(int at, Vector3 place) =>
                (values[at], values[at + 1], values[at + 2]) = (place.x / scale, place.y / scale, place.z / scale);
        }

        /// <summary>The same rotation, written so that values in between can be taken.</summary>
        private static Quaternion Closest(Quaternion turn, ref Quaternion last)
        {
            if (Quaternion.Dot(turn, last) < 0f) turn = new Quaternion(-turn.x, -turn.y, -turn.z, -turn.w);
            return last = turn;
        }
    }
}
