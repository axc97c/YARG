using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Extensions;
using YARG.Core.Logging;
using YARG.Core.Replays;
using YARG.Core.Song;
using YARG.Helpers;
using YARG.Settings;

namespace YARG.Song
{
    /// <summary>
    /// How missing difficulties are generated. Saved in the score database, so the values must not change.
    /// </summary>
    public enum AutoDifficultyStyle
    {
        Off = 0,
        GuitarHero = 1,
        RockBand = 2,
    }

    /// <summary>
    /// Generates the difficulties a song lacks for five-fret guitar and bass from its Expert chart.
    /// </summary>
    public static class AutoDifficulty
    {
        /// <summary>
        /// Makes one lower difficulty from Expert; the same shape as <see cref="DifficultyReducer.Reduce"/>.
        /// </summary>
        public delegate InstrumentDifficulty<GuitarNote> Reduce(SongChart chart,
            InstrumentDifficulty<GuitarNote> expert, Difficulty target);

        private static readonly Instrument[] _instruments = { Instrument.FiveFretGuitar, Instrument.FiveFretBass };
        private static readonly Difficulty[] _targets = { Difficulty.Hard, Difficulty.Medium, Difficulty.Easy };

        // Lazy, so each model is loaded (or fails and is logged) only once
        private static readonly Lazy<DifficultyReducer> _guitarHero = new(() => Load("reduction-gh.json"));
        private static readonly Lazy<DifficultyReducer> _rockBand = new(() => Load("reduction-rb.json"));

        private static DifficultyReducer Load(string fileName)
        {
            try
            {
                return DifficultyReducer.Load(Path.Combine(PathHelper.StreamingAssetsPath, "Reduction", fileName));
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Failed to load the auto difficulty model! Only authored difficulties are available.");
                return null;
            }
        }

        private static DifficultyReducer GetReducer(AutoDifficultyStyle style) => style switch
        {
            AutoDifficultyStyle.GuitarHero => _guitarHero.Value,
            AutoDifficultyStyle.RockBand   => _rockBand.Value,
            _                              => null
        };

        /// <summary>
        /// The version of the style's model, loading it if needed. Null if it is unavailable.
        /// </summary>
        public static string GetModelVersion(AutoDifficultyStyle style) => GetReducer(style)?.ModelVersion;

        /// <summary>
        /// Whether playing this difficulty with the current settings would use a generated chart.
        /// </summary>
        public static bool WouldGenerate(SongEntry song, Instrument instrument, Difficulty difficulty)
            => CanGenerate(instrument, song[instrument].Difficulties, difficulty) &&
                GetReducer(SettingsManager.Settings?.AutoDifficulty.Value ?? AutoDifficultyStyle.Off) != null;

        /// <summary>
        /// Whether a difficulty is missing from <paramref name="charted"/> and can be made from its Expert chart.
        /// </summary>
        public static bool CanGenerate(Instrument instrument, DifficultyMask charted, Difficulty difficulty)
        {
            // Beginner is always derived from Easy
            var source = difficulty == Difficulty.Beginner ? Difficulty.Easy : difficulty;
            return _instruments.Contains(instrument) && _targets.Contains(source) &&
                (charted & DifficultyMask.Expert) != 0 && (charted & source.ToDifficultyMask()) == 0;
        }

        /// <summary>
        /// Whether a loaded chart has notes for this difficulty. Always false for instruments that are never generated.
        /// </summary>
        public static bool HasNotes(SongChart chart, Instrument instrument, Difficulty difficulty)
            => _instruments.Contains(instrument) &&
                chart.TryGetFiveFretDifficulty(instrument, difficulty, out var track) && track.Notes.Count > 0;

        /// <summary>
        /// Whether a replay was played on a guitar or bass difficulty that has no notes in the loaded chart.
        /// </summary>
        public static bool IsMissingFrom(SongChart chart, ReplayData replay)
            => replay.Frames.Any(frame => _instruments.Contains(frame.Profile.CurrentInstrument) &&
                !HasNotes(chart, frame.Profile.CurrentInstrument, frame.Profile.CurrentDifficulty));

        /// <summary>
        /// Adds the difficulties missing from <paramref name="chart"/>. Never throws; what can't be generated stays missing.
        /// </summary>
        /// <returns>True if anything was added.</returns>
        public static bool FillMissing(SongChart chart, AutoDifficultyStyle style)
        {
            var reducer = GetReducer(style);
            return reducer != null && FillMissing(chart, reducer.Reduce);
        }

        public static bool FillMissing(SongChart chart, Reduce reduce)
        {
            bool anyAdded = false;
            foreach (var instrument in _instruments)
            {
                if (!HasNotes(chart, instrument, Difficulty.Expert))
                {
                    continue;
                }

                var track = chart.GetFiveFretTrack(instrument);
                foreach (var target in _targets)
                {
                    if (HasNotes(chart, instrument, target))
                    {
                        continue;
                    }

                    try
                    {
                        var generated = reduce(chart, track.GetDifficulty(Difficulty.Expert), target);
                        if (generated.Notes.Count == 0)
                        {
                            continue;
                        }

                        if (target == Difficulty.Easy)
                        {
                            track.TryGetDifficulty(Difficulty.Beginner, out var empty);
                            Replace(track, Difficulty.Beginner, CreateBeginner(generated, empty));
                        }

                        Replace(track, target, generated);
                        anyAdded = true;
                    }
                    catch (Exception ex)
                    {
                        YargLogger.LogException(ex, $"Failed to generate {target} for {instrument}!");
                    }
                }
            }

            return anyAdded;
        }

        // The chart loader adds empty entries for difficulties that aren't charted
        private static void Replace(InstrumentTrack<GuitarNote> track, Difficulty difficulty,
            InstrumentDifficulty<GuitarNote> notes)
        {
            track.RemoveDifficulty(difficulty);
            track.AddDifficulty(difficulty, notes);
        }

        /// <summary>
        /// Turns every Easy chord into one strummed wildcard, like the chart loader does (CreateFiveFretBeginnerNote).
        /// </summary>
        private static InstrumentDifficulty<GuitarNote> CreateBeginner(InstrumentDifficulty<GuitarNote> easy,
            InstrumentDifficulty<GuitarNote> empty)
        {
            var notes = new List<GuitarNote>(easy.Notes.Count);
            for (int i = 0; i < easy.Notes.Count; i++)
            {
                var source = easy.Notes[i];
                uint tickLength = source.TickLength;
                double timeLength = source.TimeLength;

                // Clip extended sustains, so there are no wildcards on top of wildcard sustains
                if (i + 1 < easy.Notes.Count && easy.Notes[i + 1].Tick < source.TickEnd)
                {
                    tickLength = easy.Notes[i + 1].Tick - source.Tick;
                    timeLength = easy.Notes[i + 1].Time - source.Time;
                }

                var note = new GuitarNote(FiveFretGuitarFret.Wildcard, GuitarNoteType.Strum, GuitarNoteFlags.None,
                    source.Flags, source.Time, timeLength, source.Tick, tickLength);
                if (i > 0)
                {
                    note.PreviousNote = notes[i - 1];
                    notes[i - 1].NextNote = note;
                }

                notes.Add(note);
            }

            // The engine finds unisons for the other instruments through the star power phrases of a track's lowest
            // difficulty. Keep those as they were, or generating would change the scoring of authored charts.
            var phrases = easy.Phrases.Where(phrase => phrase.Type != PhraseType.StarPower).ToList();
            if (empty != null)
            {
                phrases.AddRange(empty.Phrases.Where(phrase => phrase.Type == PhraseType.StarPower));
            }

            phrases = phrases.OrderBy(phrase => phrase.Tick).ToList();
            return new InstrumentDifficulty<GuitarNote>(easy.Instrument, Difficulty.Beginner, notes, phrases,
                easy.TextEvents.ToList());
        }
    }
}
