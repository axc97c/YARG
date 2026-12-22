#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Extensions;

namespace YARG.Song
{
    /// <summary>
    /// Builds the lower difficulties of a five-fret part from its Expert chart, with models trained on official charts.
    /// </summary>
    public sealed class DifficultyReducer
    {
        private const int FORMAT = 1;
        private const int FEATURE_VERSION = 1;

        private readonly TreeEnsemble _keep;
        private readonly TreeEnsemble _fret;

        public string ModelVersion { get; }

        [JsonConstructor]
        private DifficultyReducer(int format, int feature_version, string model_version, TreeEnsemble keep,
            TreeEnsemble fret)
        {
            if (format != FORMAT || feature_version != FEATURE_VERSION)
            {
                throw new InvalidDataException($"Unsupported model format {format}, features {feature_version}");
            }

            if (keep is not { ScoreCount: 1 } || fret is not { ScoreCount: > 0 } || fret.ScoreCount != fret.Classes.Length)
            {
                throw new InvalidDataException("A model is missing or has the wrong number of scores");
            }

            ModelVersion = model_version;
            _keep = keep;
            _fret = fret;
        }

        /// <summary>
        /// Loads an exported model file. Throws if it is missing, damaged or of an unsupported version.
        /// </summary>
        public static DifficultyReducer Load(string path)
        {
            using var reader = new JsonTextReader(File.OpenText(path));
            return new JsonSerializer().Deserialize<DifficultyReducer>(reader)
                ?? throw new InvalidDataException("Empty model file");
        }

        /// <summary>
        /// Generates Hard, Medium or Easy. Neither the chart nor the Expert difficulty is changed.
        /// </summary>
        public InstrumentDifficulty<GuitarNote> Reduce(SongChart chart, InstrumentDifficulty<GuitarNote> expert,
            Difficulty target)
        {
            int difficultyFeature = target switch
            {
                Difficulty.Hard   => 0,
                Difficulty.Medium => 1,
                Difficulty.Easy   => 2,
                _ => throw new ArgumentOutOfRangeException(nameof(target), target, "Can't generate this difficulty")
            };

            var masks = new int[expert.Notes.Count]; // In the models' format; 0 if the note is dropped
            var features = ReductionFeatures.Calculate(chart.SyncTrack, expert.Notes);
            for (int i = 0; i < masks.Length; i++)
            {
                features[i][0] = difficultyFeature;
                if (_keep.Score(features[i], 0) >= 0)
                {
                    masks[i] = PickMask(features[i], ReductionFeatures.ToModelMask(expert.Notes[i].NoteMask));
                }
            }

            var notes = BuildNotes(expert.Notes, masks);
            return new InstrumentDifficulty<GuitarNote>(expert.Instrument, target, notes,
                GetPhrases(expert.Phrases, notes), expert.TextEvents.Duplicate());
        }

        // The likeliest chord with no more notes and no wider a span than the Expert chord
        private int PickMask(float[] features, int expertMask)
        {
            var (expertSize, expertSpan) = GetShape(expertMask);
            int best = 0;
            double bestScore = double.NegativeInfinity;
            for (int i = 0; i < _fret.Classes.Length; i++)
            {
                var (size, span) = GetShape(_fret.Classes[i]);
                if (size > expertSize || span > expertSpan)
                {
                    continue;
                }

                double score = _fret.Score(features, i);
                if (score > bestScore)
                {
                    best = i;
                    bestScore = score;
                }
            }

            return _fret.Classes[best];
        }

        // An open note counts as one note without a span, and isn't counted next to fretted notes
        private static (int size, int span) GetShape(int mask)
        {
            var (lowest, highest) = ReductionFeatures.GetFretRange(mask);
            return (Math.Max(ReductionFeatures.CountBits(mask & 0b1_1111), 1), highest - lowest);
        }

        private static List<GuitarNote> BuildNotes(List<GuitarNote> expert, int[] masks)
        {
            var kept = new List<int>();
            // Which solo and star power phrase each Expert note is in, or 0 for none
            var solos = new int[masks.Length];
            var starPower = new int[masks.Length];
            int soloCount = 0;
            int starPowerCount = 0;
            for (int i = 0; i < masks.Length; i++)
            {
                soloCount += expert[i].IsSoloStart ? 1 : 0;
                starPowerCount += expert[i].IsStarPowerStart ? 1 : 0;
                solos[i] = expert[i].IsSolo ? soloCount : 0;
                starPower[i] = expert[i].IsStarPower ? starPowerCount : 0;
                if (masks[i] != 0)
                {
                    kept.Add(i);
                }
            }

            var notes = new List<GuitarNote>(kept.Count);
            uint sustainedUntil = 0;
            for (int k = 0; k < kept.Count; k++)
            {
                int index = kept[k];
                int next = k + 1 < kept.Count ? kept[k + 1] : -1;
                var source = expert[index];
                int mask = masks[index];

                // A HOPO needs the chord right before it, on other frets
                var type = source.Type;
                if (type == GuitarNoteType.Hopo &&
                    (index == 0 || masks[index - 1] == 0 || masks[index - 1] == mask))
                {
                    type = GuitarNoteType.Strum;
                }

                uint tickLength = 0;
                double timeLength = 0;
                foreach (var child in source.AllNotes)
                {
                    if (child.TickLength > tickLength)
                    {
                        tickLength = child.TickLength;
                        timeLength = child.TimeLength;
                    }
                }

                // End the sustain where one of its frets is played again: in Expert they may have been different
                // frets, but these couldn't be held and played at the same time
                for (int j = k + 1; j < kept.Count && expert[kept[j]].Tick < source.Tick + tickLength; j++)
                {
                    if ((masks[kept[j]] & mask) != 0)
                    {
                        tickLength = expert[kept[j]].Tick - source.Tick;
                        timeLength = expert[kept[j]].Time - source.Time;
                    }
                }

                var guitarFlags = GuitarNoteFlags.None;
                if ((next >= 0 && source.Tick + tickLength > expert[next].Tick) ||
                    (tickLength > 0 && sustainedUntil > source.Tick))
                {
                    guitarFlags = GuitarNoteFlags.ExtendedSustain;
                }

                sustainedUntil = Math.Max(sustainedUntil, source.Tick + tickLength);

                var flags = source.Flags & NoteFlags.BigRockEnding;
                flags |= GetPhraseFlags(solos, k, kept, NoteFlags.Solo, NoteFlags.SoloStart, NoteFlags.SoloEnd);
                flags |= GetPhraseFlags(starPower, k, kept, NoteFlags.StarPower, NoteFlags.StarPowerStart,
                    NoteFlags.StarPowerEnd);

                // If the note that ends a coda was dropped, the last one before it takes over
                for (int i = index; i < (next >= 0 ? next : expert.Count); i++)
                {
                    foreach (var child in expert[i].AllNotes)
                    {
                        flags |= child.Flags & NoteFlags.CodaEnd;
                    }
                }

                var previousNote = k > 0 ? notes[k - 1] : null;
                GuitarNote? parent = null;
                for (int bit = 0; bit < 6; bit++)
                {
                    if ((mask >> bit & 1) == 0)
                    {
                        continue;
                    }

                    var fret = bit == 5 ? FiveFretGuitarFret.Open : FiveFretGuitarFret.Green + bit;
                    var note = new GuitarNote(fret, type, guitarFlags, flags, source.Time, timeLength, source.Tick,
                        tickLength)
                    {
                        PreviousNote = previousNote,
                    };

                    if (parent == null)
                    {
                        parent = note;
                        notes.Add(note);
                    }
                    else
                    {
                        parent.AddChildNote(note);
                    }
                }

                if (previousNote != null)
                {
                    foreach (var child in previousNote.AllNotes)
                    {
                        child.NextNote = parent;
                    }
                }
            }

            return notes;
        }

        private static NoteFlags GetPhraseFlags(int[] phrases, int k, List<int> kept, NoteFlags inside,
            NoteFlags start, NoteFlags end)
        {
            int phrase = phrases[kept[k]];
            if (phrase == 0)
            {
                return NoteFlags.None;
            }

            var flags = inside;
            if (k == 0 || phrases[kept[k - 1]] != phrase)
            {
                flags |= start;
            }

            if (k == kept.Count - 1 || phrases[kept[k + 1]] != phrase)
            {
                flags |= end;
            }

            return flags;
        }

        // Lanes are left out: they need every one of their Expert notes
        private static List<Phrase> GetPhrases(List<Phrase> expertPhrases, List<GuitarNote> notes)
        {
            var phrases = new List<Phrase>();
            foreach (var phrase in expertPhrases)
            {
                if (phrase.Type is PhraseType.TremoloLane or PhraseType.TrillLane)
                {
                    continue;
                }

                // A star power phrase without notes could never be completed. One of length 0 covers its own tick.
                if (phrase.Type == PhraseType.StarPower && !notes.Exists(note => note.Tick == phrase.Tick ||
                    (note.Tick > phrase.Tick && note.Tick < phrase.TickEnd)))
                {
                    continue;
                }

                phrases.Add(phrase.Clone());
            }

            return phrases;
        }
    }
}
