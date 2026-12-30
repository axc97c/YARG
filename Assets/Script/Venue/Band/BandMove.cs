using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace YARG.Venue
{
    /// <summary>
    /// A captured performance of a member of the band from the original games. Those for in the songs are about 50 seconds
    /// long, the others 10 to 20. They are in Resources/Band/Moves, made by Tools/band/moves.py and BandMovesBuilder.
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
            SingWithGuitar,
            /// <summary>Only after songs, as bassists and guitarists do the same in them.</summary>
            Bass,
            Drums,
            /// <summary>On the stool, in a long break, after the last drums and before the first ones.</summary>
            DrumsBreak, DrumsOutro, DrumsCount
        }

        public enum Moment
        {
            Song,
            /// <summary>After the song, or when the player fails it.</summary>
            Win, Lose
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

            /// <summary>
            /// How much the left and the right hand hold on to the guitar. Only stored for the moves after songs, as they always
            /// do in them.
            /// </summary>
            public readonly int Holds = -1;

            /// <summary>
            /// For drummers how far the hips are from where they sit, instead of the place of the body. The value after its
            /// rotation is how much of the body the move is for: 0 if it leaves the hips and legs on the stool.
            /// </summary>
            public readonly int Seat = -1;

            public readonly int Count;

            /// <summary>How many of the values are stored. The others are 1.</summary>
            public readonly int Stored;

            /// <summary>Where rotations are.</summary>
            public readonly int[] Turns;

            public Layout(Kind kind, Moment moment)
            {
                bool hasGuitar = kind is Kind.Guitar or Kind.GuitarWait or Kind.BassWait or Kind.SingWithGuitar or Kind.Bass;
                bool hasSticks = kind is Kind.Drums or Kind.DrumsBreak or Kind.DrumsOutro or Kind.DrumsCount;
                Muscles = Enumerable.Range(0, 15).Concat(Enumerable.Range(21, hasGuitar || hasSticks ? 34 : 74)).ToArray();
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

                if (hasSticks)
                {
                    Seat = Muscles.Length;
                    Count++;
                }

                Stored = Count;
                if (hasGuitar)
                {
                    Holds = Count;
                    Count += 2;
                    Stored = moment == Moment.Song ? Holds : Count;
                }

                Turns = turns.ToArray();
            }
        }

        /// <summary>Values are stored as this share of a short.</summary>
        public const float STEP = 1f / 8000f;

        private const float LOOP_BLEND = 0.5f; // seconds

        /// <summary>What the names of a performance's parts for each of the band differ in.</summary>
        private const string PART_OF_NAME = "^((gsbd|bdgs)_)?[bdgs]_((bassist|drummer|guitarist|singer)_)?|(?<=point)(bass|drum|guit|sing)|_hand$";

        public readonly Kind             ForKind;
        public readonly Moment           When;
        /// <summary>Of the songs it is for. Those after songs have none.</summary>
        public readonly BandShow.Style   Style;
        /// <summary>In beats per minute. 0 if it follows none.</summary>
        public readonly int              Tempo;
        public readonly string           Name;
        /// <summary>How the names of the characters start that have it for themselves, or null.</summary>
        public readonly string           Character;
        /// <summary>The same move as a woman did it, or this one.</summary>
        public readonly BandMove         ForWomen;

        public readonly Layout Values;

        /// <summary>The same for everybody in the band who was captured together.</summary>
        public string Performance => Regex.Replace(Name, PART_OF_NAME, "");

        public bool IsFor(string character) => Character == null || character?.StartsWith(Character) == true;

        private static BandMove[] _all;

        /// <summary>Every move there is, without their frames.</summary>
        public static BandMove[] All => _all ??= Parse(Resources.Load<TextAsset>("Band/moves").text);

        private short[] _frames;

        private BandMove(string[] fields, bool forWomen = false)
        {
            ForKind = Enum.Parse<Kind>(fields[0]);
            if (!Enum.TryParse(fields[1], out When))
            {
                Style = Enum.Parse<BandShow.Style>(fields[1]);
            }

            Tempo = int.Parse(fields[2]);
            string[] names = fields[3].Split(", ");
            Name = names[forWomen ? 1 : 0];
            Character = fields.Length > 4 ? fields[4] : null;
            Values = new Layout(ForKind, When);
            ForWomen = names.Length > 1 && !forWomen ? new BandMove(fields, true) : this;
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
        /// blending from what comes after its last one into the first. What is only done once stays as it ends.
        /// </summary>
        public void Sample(double time, float[] pose, float[] other)
        {
            double length = (double) (_frames.Length / Values.Stored - 1) / FRAME_RATE;
            if (Tempo == 0 && ForKind is not (Kind.GuitarWait or Kind.BassWait))
            {
                Read(Math.Clamp(time, 0, length), pose);
                return;
            }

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
            int values = Values.Stored;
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

            Array.Fill(pose, 1f, values, Values.Count - values);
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
