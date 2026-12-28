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
            NoSing
        }

        public const int FRAME_RATE = 20;

        /// <summary>
        /// The parts of the body that a move is for: all of <see cref="HumanTrait.MuscleName"/> but the eyes, jaw and for
        /// guitarists the fingers.
        /// </summary>
        public static int[] GetMuscles(bool isSinger) =>
            Enumerable.Range(0, 15).Concat(Enumerable.Range(21, isSinger ? 74 : 34)).ToArray();

        /// <summary>
        /// Each frame has the muscles, the place and rotation of the body, and then for guitarists how far and which way the
        /// guitar is moved from where it hangs, seen from the hips as they are in T-pose. For singers it is the place of the
        /// microphone in the hand (in lengths of the palm), its rotation there, the place of the wrist seen from the head as it
        /// is in T-pose, and which hand it is (1 for the right one). Lengths are for a body with a human scale of 1.
        /// </summary>
        public static int GetValueCount(bool isSinger) => (isSinger ? 89 : 49) + (isSinger ? 18 : 14);

        /// <summary>Values are stored as this share of a short.</summary>
        public const float STEP = 1f / 8000f;

        /// <summary>The values about the microphone, which mean nothing halfway from one hand to the other.</summary>
        private const int HELD_VALUES = 11;

        private const float LOOP_BLEND = 0.5f; // seconds

        public readonly Kind             ForKind;
        public readonly BandShow.Style   Style;
        /// <summary>In beats per minute. 0 if it follows none.</summary>
        public readonly int              Tempo;
        public readonly string           Name;
        /// <summary>How the names of the characters start that have it for themselves, or null.</summary>
        public readonly string           Character;

        public bool IsForSinger => ForKind is Kind.Sing or Kind.NoSing;

        private static BandMove[] _all;

        /// <summary>Every move there is, without their frames.</summary>
        public static BandMove[] All => _all ??= Parse(Resources.Load<TextAsset>("Band/moves").text);

        private short[] _frames;
        private int     _values;

        private BandMove(string[] fields)
        {
            ForKind = Enum.Parse<Kind>(fields[0]);
            Style = Enum.Parse<BandShow.Style>(fields[1]);
            Tempo = int.Parse(fields[2]);
            Name = fields[3];
            Character = fields.Length > 4 ? fields[4] : null;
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
            _values = GetValueCount(IsForSinger);
            _frames = frames;
        }

        /// <summary>
        /// Writes the pose at the time, in seconds from the start of the move. It goes round after a number of whole bars,
        /// blending from what comes after its last one into the first.
        /// </summary>
        public void Sample(double time, float[] pose, float[] other)
        {
            double length = (double) (_frames.Length / _values - 1) / FRAME_RATE;
            double bar = Tempo > 0 ? 240.0 / Tempo : 0;
            double loop = bar > 0 ? Math.Floor((length - LOOP_BLEND) / bar) * bar : length - LOOP_BLEND;
            bool isFirst = time < loop;
            time = Math.Max(time, 0) % loop;
            Read(time, pose);
            if (!isFirst && time < LOOP_BLEND)
            {
                Read(loop + time, other);
                Blend(other, pose, Mathf.SmoothStep(0f, 1f, (float) time / LOOP_BLEND), pose, IsForSinger);
            }
        }

        private void Read(double time, float[] pose)
        {
            int frame = Math.Min((int) (time * FRAME_RATE), _frames.Length / _values - 2);
            float after = Mathf.Clamp01((float) (time * FRAME_RATE - frame));
            int at = frame * _values;
            int blended = _values;
            if (IsForSinger && _frames[at + _values - 1] != _frames[at + 2 * _values - 1])
            {
                blended -= HELD_VALUES; // the microphone goes to the other hand
            }

            for (int i = 0; i < _values; i++, at++)
            {
                pose[i] = Mathf.LerpUnclamped(_frames[at], _frames[at + _values], i < blended ? after : Mathf.Round(after)) * STEP;
            }
        }

        /// <summary>The result can be one of the two. Its rotations still have to be normalized.</summary>
        public static void Blend(float[] from, float[] to, float amount, float[] result, bool isSinger)
        {
            int count = GetValueCount(isSinger);
            int held = count - (isSinger ? HELD_VALUES : 7);
            int body = held - 4, heldTurn = held + 3;
            bool flipBody = AreOpposite(from, to, body), flipHeld = AreOpposite(from, to, heldTurn);
            bool changesHand = isSinger && from[count - 1] > 0.5f != to[count - 1] > 0.5f;
            for (int i = 0; i < count; i++)
            {
                bool flip = (flipBody && i >= body && i < body + 4) || (flipHeld && i >= heldTurn && i < heldTurn + 4);
                float share = changesHand && i >= held ? Mathf.Round(amount) : amount;
                result[i] = Mathf.LerpUnclamped(flip ? -from[i] : from[i], to[i], share);
            }
        }

        private static bool AreOpposite(float[] a, float[] b, int at) =>
            a[at] * b[at] + a[at + 1] * b[at + 1] + a[at + 2] * b[at + 2] + a[at + 3] * b[at + 3] < 0f;
    }
}
