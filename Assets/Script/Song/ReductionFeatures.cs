using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core.Chart;

namespace YARG.Song
{
    /// <summary>
    /// The inputs of the reduction models. They must match the Python trainer bit for bit, so keep the order of the
    /// arithmetic. The features are described in docs/auto-difficulty-reduction.md.
    /// </summary>
    public static class ReductionFeatures
    {
        public const int COUNT = 51;

        private const int FRET_MASK = 0b01_1111;
        private const int OPEN_MASK = 0b10_0000;

        /// <summary>
        /// Converts a <see cref="GuitarNote.NoteMask"/> to the models' format, where open is bit 5 instead of 6.
        /// </summary>
        public static int ToModelMask(int noteMask) => (noteMask & FRET_MASK) | (noteMask >> 1 & OPEN_MASK);

        /// <summary>
        /// Calculates one row per note. Feature 0, the target difficulty, is left for the caller to fill in.
        /// </summary>
        public static float[][] Calculate(SyncTrack sync, List<GuitarNote> notes)
        {
            int count = notes.Count;
            var rows = new float[count][];
            if (count == 0)
            {
                return rows;
            }

            uint resolution = sync.Resolution;
            var barStarts = GetBarStarts(sync, notes[^1].Tick);
            int bar = 0;

            var beats = notes.Select(note => note.Tick / (double) resolution).ToArray();
            var times = GetTimes(sync, notes, 0);
            var beatLengths = GetTimes(sync, notes, resolution).Zip(times, (end, start) => end - start).ToArray();
            var beatDensity = CountWithin(beats, 1);
            var timeDensity = CountWithin(times, 2);

            var masks = notes.Select(note => ToModelMask(note.NoteMask)).ToArray();
            var sizes = masks.Select(mask => CountBits(mask)).ToArray();
            var pitches = masks.Select(GetPitch).ToArray();
            var lowest = masks.Select(mask => GetFretRange(mask).lowest).ToArray();
            var highest = masks.Select(mask => GetFretRange(mask).highest).ToArray();

            double notesPerSecond = count > 1 ? count / Math.Max(times[^1] - times[0], 1) : 0;
            double orangeRate = masks.Count(mask => (mask & 0b1_0000) != 0) / (double) count;
            double openRate = masks.Count(mask => (mask & OPEN_MASK) != 0) / (double) count;
            double chordRate = sizes.Count(size => size > 1) / (double) count;
            var sortedLengths = beatLengths.OrderBy(length => length).ToArray();
            double medianBeatLength = (sortedLengths[(count - 1) / 2] + sortedLengths[count / 2]) / 2;

            for (int i = 0; i < count; i++)
            {
                var note = notes[i];
                bool isFirst = i == 0;
                bool isLast = i == count - 1;
                int mask = masks[i];
                int position = (int) ((ulong) (note.Tick % resolution) * 48 / resolution);

                while (bar + 1 < barStarts.Count && barStarts[bar + 1] <= note.Tick)
                {
                    bar++;
                }

                uint sustain = 0;
                foreach (var child in note.AllNotes)
                {
                    sustain = Math.Max(sustain, child.TickLength);
                }

                var row = new float[COUNT];
                int column = 1;
                void Add(double value) => row[column++] = (float) value;

                Add(position);
                Add(GetSalience(position));
                Add((note.Tick - barStarts[bar]) / resolution);
                Add(isFirst ? 8 : Math.Clamp(beats[i] - beats[i - 1], 0, 8));
                Add(isLast ? 8 : Math.Clamp(beats[i + 1] - beats[i], 0, 8));
                Add(isFirst ? 8 : Math.Clamp(times[i] - times[i - 1], 0, 8));
                Add(isLast ? 8 : Math.Clamp(times[i + 1] - times[i], 0, 8));
                Add(beatLengths[i]);
                Add(beatDensity[i]);
                Add(timeDensity[i]);
                Add(sizes[i]);
                Add(pitches[i]);
                Add(isFirst ? 0 : pitches[i] - pitches[i - 1]);
                Add(isLast ? 0 : pitches[i + 1] - pitches[i]);
                Add(!isFirst && mask == masks[i - 1] ? 1 : 0);
                Add(sustain / (double) resolution);
                Add((int) note.Type);
                Add(isFirst || Math.Floor(beats[i]) != Math.Floor(beats[i - 1]) ? 1 : 0);
                Add(mask);
                for (int bit = 0; bit < 6; bit++)
                {
                    Add(mask >> bit & 1);
                }

                Add(notesPerSecond);
                Add(orangeRate);
                Add(openRate);
                Add(chordRate);
                Add(medianBeatLength);

                Add(lowest[i]);
                Add(highest[i]);
                for (int offset = -3; offset <= 3; offset++)
                {
                    if (offset != 0)
                    {
                        Add(i + offset >= 0 && i + offset < count ? masks[i + offset] : 0);
                    }
                }

                for (int window = 4; window <= 16; window *= 2)
                {
                    int localLowest = 9;
                    int localHighest = -1;
                    for (int j = Math.Max(i - window, 0); j <= Math.Min(i + window, count - 1); j++)
                    {
                        localLowest = Math.Min(localLowest, lowest[j] < 0 ? 9 : lowest[j]);
                        localHighest = Math.Max(localHighest, highest[j]);
                    }

                    Add(localLowest);
                    Add(localHighest);
                    Add(lowest[i] - localLowest);
                    Add(localHighest - highest[i]);
                }

                rows[i] = row;
            }

            return rows;
        }

        /// <summary>
        /// The lowest and highest fret (0-4) in a mask, or -1 for an open note.
        /// </summary>
        public static (int lowest, int highest) GetFretRange(int mask)
        {
            int lowest = -1;
            int highest = -1;
            for (int fret = 0; fret < 5; fret++)
            {
                if ((mask >> fret & 1) != 0)
                {
                    lowest = lowest < 0 ? fret : lowest;
                    highest = fret;
                }
            }

            return (lowest, highest);
        }

        public static int CountBits(int mask)
        {
            int count = 0;
            for (; mask != 0; mask &= mask - 1)
            {
                count++;
            }

            return count;
        }

        // Average fret, or -1 if there is an open note
        private static double GetPitch(int mask)
        {
            if ((mask & OPEN_MASK) != 0)
            {
                return -1;
            }

            int sum = 0;
            for (int fret = 0; fret < 5; fret++)
            {
                sum += (mask >> fret & 1) * fret;
            }

            return sum / (double) CountBits(mask);
        }

        private static double GetSalience(int position)
        {
            if (position == 0) return 5;
            if (position % 24 == 0) return 4;
            if (position % 12 == 0) return 3;
            if (position % 8 == 0) return 2;
            if (position % 4 == 0) return 1.5;
            if (position % 6 == 0) return 1;
            return 0;
        }

        // SyncTrack.TickToTime isn't used because it rounds differently
        private static double[] GetTimes(SyncTrack sync, List<GuitarNote> notes, uint tickOffset)
        {
            var tempos = sync.Tempos;
            var times = new double[notes.Count];

            int tempo = 0;
            double tempoTime = 0;
            double secondsPerTick = 60 / (GetExactBpm(tempos[0]) * sync.Resolution);
            for (int i = 0; i < times.Length; i++)
            {
                uint tick = notes[i].Tick + tickOffset;
                while (tempo + 1 < tempos.Count && tempos[tempo + 1].Tick <= tick)
                {
                    tempoTime += (tempos[tempo + 1].Tick - tempos[tempo].Tick) * secondsPerTick;
                    tempo++;
                    secondsPerTick = 60 / (GetExactBpm(tempos[tempo]) * sync.Resolution);
                }

                times[i] = tempoTime + (tick - tempos[tempo].Tick) * secondsPerTick;
            }

            return times;
        }

        // YARG converts the tempos of a .mid in single precision. Those of a .chart are exact already.
        private static double GetExactBpm(TempoChange tempo)
        {
            double bpm = tempo.BeatsPerMinute;
            double microseconds = Math.Round(60e6 / bpm);
            return TempoChange.MicroSecondsToBpm((long) microseconds) == bpm ? 60e6 / microseconds : bpm;
        }

        // SyncTrack.Beatlines isn't used because it can hold authored beatlines
        private static List<double> GetBarStarts(SyncTrack sync, uint lastTick)
        {
            var barStarts = new List<double>();
            for (int i = 0; i < sync.TimeSignatures.Count; i++)
            {
                var signature = sync.TimeSignatures[i];
                double length = sync.Resolution * signature.Numerator * 4 / (double) signature.Denominator;
                if (length <= 0)
                {
                    continue;
                }

                uint end = i + 1 < sync.TimeSignatures.Count ? sync.TimeSignatures[i + 1].Tick : lastTick + 1;
                for (int j = 0; signature.Tick + j * length < end; j++)
                {
                    barStarts.Add(Math.Round(signature.Tick + j * length));
                }
            }

            return barStarts;
        }

        // How many of the (ascending) values are within the given distance of each value
        private static int[] CountWithin(double[] values, double distance)
        {
            var counts = new int[values.Length];
            int start = 0;
            int end = 0;
            for (int i = 0; i < values.Length; i++)
            {
                while (values[start] < values[i] - distance)
                {
                    start++;
                }

                while (end < values.Length && values[end] <= values[i] + distance)
                {
                    end++;
                }

                counts[i] = end - start;
            }

            return counts;
        }
    }
}
