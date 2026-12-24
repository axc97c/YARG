using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core.Chart;

namespace YARG.Tour
{
    /// <summary>
    /// Follows how well an objective is going during a song. Notes are chords: a chord counts as one.
    /// </summary>
    public class TourObjectiveTracker
    {
        /// <summary>A part of the song that the objective is about, to show to the player.</summary>
        public class Part
        {
            public double Start;
            public double End;
            public int    Total;
            public int    Hit;
            public int    Judged;
        }

        // A star power phrase gives a quarter of a bar, and a full bar lasts for 8 measures
        private const double PHRASE_BARS      = 0.25;
        private const double MEASURES_PER_BAR = 8;

        public readonly TourObjective Objective;

        /// <summary>
        /// The parts that count: marked sections, the busiest or last part of the song, or solos. Empty for the others.
        /// </summary>
        public readonly List<Part> Parts = new();

        /// <summary>How much was reached so far, in what the objective counts.</summary>
        public double Done { get; private set; }
        /// <summary>What <see cref="Done"/> is a share of, for the whole song.</summary>
        public double Total { get; private set; }

        private readonly float  _targets;
        private readonly int    _notes;
        private readonly double _measureSeconds;
        private readonly double _notesPerMeasure;

        private int    _streak;
        private int    _breaks;
        /// <summary>A streak was broken, and not yet followed by enough clean notes.</summary>
        private bool   _recovering;

        /// <param name="targets">What the targets are multiplied by, from perks.</param>
        /// <param name="notes">All notes that can be missed.</param>
        public TourObjectiveTracker(TourObjective objective, float targets, IReadOnlyList<GuitarNote> notes, SyncTrack syncTrack,
            IReadOnlyList<Section> sections)
        {
            Objective = objective;
            _targets = targets;
            _notes = notes.Count;
            if (_notes == 0)
            {
                return;
            }

            double end = notes[^1].Time;
            double measures = syncTrack.GetMeasurePosition(notes[^1].Tick) - syncTrack.GetMeasurePosition(notes[0].Tick);
            _measureSeconds = (end - notes[0].Time) / Math.Max(1, measures);
            _notesPerMeasure = _notes / Math.Max(1, measures);

            // A phrase at the very end can't be used any more
            var phrases = notes.Where(note => note.IsStarPowerEnd && note.Time < end).ToList();
            switch (objective.Measure)
            {
                case TourMeasure.Activations:
                case TourMeasure.MultiplierActivations:
                    Total = Math.Max(1, Math.Floor(phrases.Count * PHRASE_BARS / 0.5));
                    break;
                case TourMeasure.FullActivations:
                    Total = Math.Max(1, Math.Floor(phrases.Count * PHRASE_BARS));
                    break;
                case TourMeasure.StarPowerNotes:
                    SetStarPowerEarned(0);
                    break;
                case TourMeasure.StarPowerTime:
                    double perPhrase = PHRASE_BARS * MEASURES_PER_BAR * _measureSeconds;
                    Total = phrases.Sum(note => Math.Min(perPhrase, end - note.Time));
                    break;
                case TourMeasure.StreakNotes:
                    Total = _notes;
                    break;
                case TourMeasure.Sections:
                    AddSections(notes, sections, 1);
                    Total = Parts.Count;
                    break;
                case TourMeasure.MarkedSections:
                    AddSections(notes, sections, objective.Every.Value);
                    Total = Parts.Count;
                    break;
                case TourMeasure.SoloNotes:
                    AddSolos(notes);
                    Total = Parts.Sum(part => part.Total);
                    break;
                case TourMeasure.BusiestNotes:
                    AddBusiest(notes, objective.Seconds.Value);
                    Total = Parts[0].Total;
                    break;
                case TourMeasure.LastNotes:
                    double start = end * (1 - objective.Part.Value);
                    Parts.Add(new Part { Start = start, End = end, Total = notes.Count(note => note.Time >= start) });
                    Total = Parts[0].Total;
                    break;
                case TourMeasure.LongNotes:
                    Total = notes.SelectMany(GetLongNotes).Sum(note => note.TimeLength);
                    break;
                case TourMeasure.Comebacks:
                case TourMeasure.Overstrums:
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(objective));
            }
        }

        /// <summary>The result so far, in the unit of the targets.</summary>
        public double Result => Objective.Measure switch
        {
            TourMeasure.Overstrums => _notes == 0 ? 0 : 100 * Done / _notes,
            // No breaks at all is the best there is
            TourMeasure.Comebacks when _breaks == 0 => 100,
            _ => Total <= 0 ? 0 : Math.Min(100, 100 * Done / Total),
        };

        public double ZeroAt => Objective.ZeroAt * TargetMultiplier;
        public double FullAt => Objective.FullAt * TargetMultiplier;

        /// <summary>Where less is better, an easier target is a higher one.</summary>
        private double TargetMultiplier => Objective.FullAt < Objective.ZeroAt ? 2 - _targets : _targets;

        /// <summary>The result as a share of the full reward, 0-1.</summary>
        public float Share => (float) Math.Clamp((Result - ZeroAt) / (FullAt - ZeroAt), 0, 1);

        #region Setup

        private static IEnumerable<GuitarNote> GetLongNotes(GuitarNote note)
        {
            // The engine follows the notes of a chord one by one only if they end at different moments
            if (!note.IsDisjoint)
            {
                return note.IsSustain ? new[] { note } : Enumerable.Empty<GuitarNote>();
            }

            var result = new List<GuitarNote>();
            foreach (var chordNote in note.AllNotes)
            {
                if (chordNote.IsSustain)
                {
                    result.Add(chordNote);
                }
            }

            return result;
        }

        private void AddSections(IReadOnlyList<GuitarNote> notes, IReadOnlyList<Section> sections, int every)
        {
            var starts = sections.Select(section => section.Time).Where(time => time > notes[0].Time).ToList();
            starts.Insert(0, notes[0].Time);
            var all = starts.Select((start, i) => new Part
            {
                Start = start,
                End = i + 1 < starts.Count ? starts[i + 1] : notes[^1].TimeEnd + 0.001,
            }).ToList();
            foreach (var note in notes)
            {
                all.First(part => note.Time < part.End).Total++;
            }

            // Counted from the end, so that a song with a single section still has one
            var played = all.Where(part => part.Total > 0).ToList();
            Parts.AddRange(played.Where((_, i) => (played.Count - 1 - i) % every == 0));
        }

        private void AddSolos(IReadOnlyList<GuitarNote> notes)
        {
            foreach (var note in notes.Where(note => note.IsSolo))
            {
                if (Parts.Count == 0 || note.IsSoloStart)
                {
                    Parts.Add(new Part { Start = note.Time });
                }

                Parts[^1].End = note.Time;
                Parts[^1].Total++;
            }
        }

        private void AddBusiest(IReadOnlyList<GuitarNote> notes, double seconds)
        {
            int best = 0;
            int bestCount = 0;
            int last = 0;
            for (int first = 0; first < notes.Count; first++)
            {
                while (last < notes.Count && notes[last].Time <= notes[first].Time + seconds)
                {
                    last++;
                }

                if (last - first > bestCount)
                {
                    best = first;
                    bestCount = last - first;
                }
            }

            Parts.Add(new Part { Start = notes[best].Time, End = notes[best].Time + seconds, Total = bestCount });
        }

        #endregion

        #region During the song

        public void HitNote(GuitarNote note, bool starPower)
        {
            _streak++;
            switch (Objective.Measure)
            {
                case TourMeasure.StarPowerNotes when starPower:
                    Done++;
                    break;
                case TourMeasure.StreakNotes when _streak >= Objective.Notes:
                    // The whole streak counts from the moment it is long enough
                    Done += _streak == Objective.Notes ? _streak : 1;
                    break;
                case TourMeasure.Comebacks when _recovering && _streak >= Objective.Notes:
                    _recovering = false;
                    Done++;
                    break;
            }

            JudgeNote(note, true);
        }

        public void MissNote(GuitarNote note)
        {
            BreakStreak();
            JudgeNote(note, false);
        }

        public void Overstrum()
        {
            BreakStreak();
            if (Objective.Measure == TourMeasure.Overstrums)
            {
                Done++;
            }
        }

        private void BreakStreak()
        {
            // Several misses in a row are one break
            if (_streak > 0 && Objective.Measure == TourMeasure.Comebacks)
            {
                _breaks++;
                _recovering = true;
                Total = _breaks;
            }

            _streak = 0;
        }

        private void JudgeNote(GuitarNote note, bool hit)
        {
            var part = Parts.FirstOrDefault(part => IsIn(part, note));
            if (part == null)
            {
                return;
            }

            part.Judged++;
            part.Hit += hit ? 1 : 0;
            if (Objective.Measure is TourMeasure.Sections or TourMeasure.MarkedSections)
            {
                Done = Parts.Count(section => section.Judged == section.Total && 100f * section.Hit / section.Total >= Objective.Accuracy);
            }
            else
            {
                Done += hit ? 1 : 0;
            }
        }

        private bool IsIn(Part part, GuitarNote note)
        {
            // Sections follow each other, so a note on the border belongs to the next one
            bool beforeEnd = Objective.Measure is TourMeasure.Sections or TourMeasure.MarkedSections
                ? note.Time < part.End
                : note.Time <= part.End;
            return note.Time >= part.Start && beforeEnd;
        }

        /// <param name="note">The long note, or the part of a chord that ends on its own.</param>
        public void EndLongNote(GuitarNote note, double time)
        {
            if (Objective.Measure == TourMeasure.LongNotes)
            {
                Done += Math.Clamp(time - note.Time, 0, note.TimeLength);
            }
        }

        /// <param name="full">With a full bar.</param>
        /// <param name="highestMultiplier">With the highest multiplier there is without star power.</param>
        public void ActivateStarPower(bool full, bool highestMultiplier)
        {
            if (Objective.Measure == TourMeasure.Activations ||
                (Objective.Measure == TourMeasure.FullActivations && full) ||
                (Objective.Measure == TourMeasure.MultiplierActivations && highestMultiplier))
            {
                Done++;
            }
        }

        /// <param name="seconds">In total so far.</param>
        public void SetStarPowerTime(double seconds)
        {
            if (Objective.Measure == TourMeasure.StarPowerTime)
            {
                Done = seconds;
            }
        }

        /// <param name="bars">In total so far, with what the song started with.</param>
        public void SetStarPowerEarned(double bars)
        {
            if (Objective.Measure == TourMeasure.StarPowerNotes)
            {
                // At least one activation, or a song without any star power would be a perfect one
                Total = Math.Max(0.5, bars) * MEASURES_PER_BAR * _notesPerMeasure;
            }
        }

        #endregion
    }
}
