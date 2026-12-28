using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace YARG.Venue
{
    /// <summary>
    /// A captured performance of a guitarist or singer from the original games, about 50 seconds long. They are in
    /// Resources/Band/Moves, made by Tools/band/moves.py and BandMovesBuilder.
    /// </summary>
    public class BandMove
    {
        public enum Kind
        {
            Guitar,
            /// <summary>With the instrument, before the band member has something to play.</summary>
            GuitarWait, BassWait,
            Sing,
            /// <summary>With the microphone down.</summary>
            NoSing,
            /// <summary>With a microphone stand, which some take the microphone from or carry around.</summary>
            SingAtStand,
            /// <summary>With a guitar, and the microphone on a stand.</summary>
            SingWithGuitar
        }

        public const int FRAME_RATE = 20;

        /// <summary>
        /// Where the values of a frame are. Each has the muscles, then the place and rotation of the body. Lengths are for a body
        /// with a human scale of 1.
        /// </summary>
        public class Layout
        {
            /// <summary>
            /// The parts of the body that a move is for: all of <see cref="HumanTrait.MuscleName"/> but the eyes, jaw and for
            /// guitarists the fingers.
            /// </summary>
            public readonly int[] Muscles;

            /// <summary>How far and which way the guitar is moved from where it hangs, seen from the hips as they are in T-pose.</summary>
            public readonly int Guitar = -1;

            /// <summary>
            /// The place of the microphone in the hand (in lengths of the palm), its rotation there, the place of the wrist seen
            /// from the head as it is in T-pose, and which hand it is (1 for the right one).
            /// </summary>
            public readonly int InHand = -1;

            /// <summary>
            /// The place and rotation of the microphone, and the places of the foot and top of its stand, seen from the character.
            /// All but the foot are as high as they are above the head in T-pose.
            /// </summary>
            public readonly int Stand = -1;

            /// <summary>
            /// For the left and the right hand the place of the wrist, like those of the stand, and how much it holds on to the
            /// stand or microphone.
            /// </summary>
            public readonly int Wrists = -1;

            public readonly int Count;

            /// <summary>Where rotations are.</summary>
            public readonly int[] Turns;

            public Layout(Kind kind)
            {
                bool hasGuitar = kind is Kind.Guitar or Kind.GuitarWait or Kind.BassWait or Kind.SingWithGuitar;
                Muscles = Enumerable.Range(0, 15).Concat(Enumerable.Range(21, hasGuitar ? 34 : 74)).ToArray();
                var turns = new List<int> { Muscles.Length + 3 };
                Count = Muscles.Length + 7;
                if (hasGuitar)
                {
                    Guitar = Count;
                    turns.Add(Guitar + 3);
                    Count += 7;
                }

                if (kind is Kind.Sing or Kind.NoSing)
                {
                    InHand = Count;
                    turns.Add(InHand + 3);
                    Count += 11;
                }

                if (kind is Kind.SingAtStand or Kind.SingWithGuitar)
                {
                    Stand = Count;
                    turns.Add(Stand + 3);
                    Count += 13;
                }

                if (kind == Kind.SingAtStand)
                {
                    Wrists = Count;
                    Count += 8;
                }

                Turns = turns.ToArray();
            }
        }

        /// <summary>Values are stored as this share of a short.</summary>
        public const float STEP = 1f / 8000f;

        private const float LOOP_BLEND = 0.5f; // seconds

        public readonly Kind             ForKind;
        public readonly BandShow.Style   Style;
        /// <summary>In beats per minute. 0 if it follows none.</summary>
        public readonly int              Tempo;
        public readonly string           Name;
        /// <summary>How the names of the characters start that have it for themselves, or null.</summary>
        public readonly string           Character;

        public readonly Layout Values;

        public bool IsFor(string character) => Character == null || character?.StartsWith(Character) == true;

        private static BandMove[] _all;

        /// <summary>Every move there is, without their frames.</summary>
        public static BandMove[] All => _all ??= Parse(Resources.Load<TextAsset>("Band/moves").text);

        private short[] _frames;

        private BandMove(string[] fields)
        {
            ForKind = Enum.Parse<Kind>(fields[0]);
            Style = Enum.Parse<BandShow.Style>(fields[1]);
            Tempo = int.Parse(fields[2]);
            Name = fields[3];
            Character = fields.Length > 4 ? fields[4] : null;
            Values = new Layout(ForKind);
        }

        public static BandMove[] Parse(string list) => list.Split('\n').Select(line => line.Trim())
            .Where(line => line.Length > 0 && line[0] != '#').Select(line => new BandMove(line.Split("; "))).ToArray();

        /// <summary>Reads the frames, which takes a few milliseconds the first time.</summary>
        public void Load()
        {
            if (_frames != null)
            {
                return;
            }

            byte[] data = Resources.Load<TextAsset>($"Band/Moves/{Name}").bytes;
            var frames = new short[data.Length / 2];
            Buffer.BlockCopy(data, 0, frames, 0, data.Length);
            _frames = frames;
        }

        /// <summary>
        /// Writes the pose at the time, in seconds from the start of the move. It goes round after a number of whole bars,
        /// blending from what comes after its last one into the first.
        /// </summary>
        public void Sample(double time, float[] pose, float[] other)
        {
            double length = (double) (_frames.Length / Values.Count - 1) / FRAME_RATE;
            double bar = Tempo > 0 ? 240.0 / Tempo : 0;
            double loop = bar > 0 ? Math.Floor((length - LOOP_BLEND) / bar) * bar : length - LOOP_BLEND;
            bool isFirst = time < loop;
            time = Math.Max(time, 0) % loop;
            Read(time, pose);
            if (!isFirst && time < LOOP_BLEND)
            {
                Read(loop + time, other);
                Blend(other, pose, Mathf.SmoothStep(0f, 1f, (float) time / LOOP_BLEND), Values);
            }
        }

        private void Read(double time, float[] pose)
        {
            int values = Values.Count;
            int frame = Math.Min((int) (time * FRAME_RATE), _frames.Length / values - 2);
            float after = Mathf.Clamp01((float) (time * FRAME_RATE - frame));
            int at = frame * values;
            int blended = values;
            if (Values.InHand >= 0 && _frames[at + values - 1] != _frames[at + 2 * values - 1])
            {
                blended = Values.InHand; // the microphone goes to the other hand
            }

            for (int i = 0; i < values; i++, at++)
            {
                pose[i] = Mathf.LerpUnclamped(_frames[at], _frames[at + values], i < blended ? after : Mathf.Round(after)) * STEP;
            }
        }

        /// <summary>
        /// Changes the second of the two to be in between, and also the first. Rotations still have to be normalized.
        /// </summary>
        public static void Blend(float[] from, float[] to, float amount, Layout values)
        {
            foreach (int turn in values.Turns)
            {
                if (AreOpposite(from, to, turn))
                {
                    for (int i = turn; i < turn + 4; i++)
                    {
                        from[i] = -from[i];
                    }
                }
            }

            // Values about the microphone mean nothing halfway from one hand to the other
            int last = values.Count - 1;
            bool changesHand = values.InHand >= 0 && from[last] > 0.5f != to[last] > 0.5f;
            for (int i = 0; i < values.Count; i++)
            {
                float share = changesHand && i >= values.InHand ? Mathf.Round(amount) : amount;
                to[i] = Mathf.LerpUnclamped(from[i], to[i], share);
            }
        }

        private static bool AreOpposite(float[] a, float[] b, int at) =>
            a[at] * b[at] + a[at + 1] * b[at + 1] + a[at + 2] * b[at + 2] + a[at + 3] * b[at + 3] < 0f;
    }
}
