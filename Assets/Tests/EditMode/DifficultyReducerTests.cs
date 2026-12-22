using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using YARG.Core;
using YARG.Core.Chart;

namespace YARG.Tests.EditMode
{
    /// <summary>
    /// Runs the difficulty reducer with made-up models and charts. It lives in Assembly-CSharp, which test assemblies
    /// cannot reference, so it is reached by reflection.
    /// </summary>
    public class DifficultyReducerTests
    {
        private const int GREEN = 1, RED = 2, YELLOW = 4, BLUE = 8, ORANGE = 16;
        private const int OPEN = 64;       // In a note mask
        private const int MODEL_OPEN = 32; // In a model

        private const string KEEP_ALL = "{'classes':[0,1],'baseline':[1],'trees':[]}";

        private static readonly Type Reducer = Type.GetType("YARG.Song.DifficultyReducer, Assembly-CSharp");

        [Test]
        public void NumericSplitsSendEqualValuesLeft()
        {
            // pos48 <= 24 scores exactly 0, which is just enough to keep a note
            var model = Model(Keep(Split(1, 24, Leaf(0), Leaf(-1))), Fret(GREEN));
            var result = Reduce(model, Difficulty.Hard, Note(0, GREEN), Note(240, GREEN), Note(250, GREEN), Note(480, GREEN));
            Assert.AreEqual(new uint[] { 0, 240, 480 }, result.Notes.Select(note => note.Tick));
        }

        [TestCase(Difficulty.Hard, 0)]
        [TestCase(Difficulty.Medium, 1)]
        [TestCase(Difficulty.Easy, 1)]
        public void CategoricalSplitsSendListedValuesLeft(Difficulty target, int expected)
        {
            var result = Reduce(Model(Keep(CategorySplit(0, "1,2", Leaf(1), Leaf(-1))), Fret(GREEN)), target, Note(0, GREEN));
            Assert.AreEqual(target, result.Difficulty);
            Assert.AreEqual(expected, result.Notes.Count);
        }

        // The later a class is listed, the higher it scores
        [TestCase(GREEN | RED, GREEN | RED)]
        [TestCase(GREEN | YELLOW, GREEN | RED)]
        [TestCase(RED | ORANGE, GREEN | BLUE)]
        [TestCase(ORANGE, OPEN)]
        [TestCase(OPEN, OPEN)]
        [TestCase(OPEN | GREEN, OPEN)]
        [TestCase(OPEN | GREEN | RED, GREEN | RED)]
        public void PicksTheLikeliestShapeThatIsNoHarder(int expert, int expected)
        {
            var model = Model(KEEP_ALL, Fret(GREEN, MODEL_OPEN, GREEN | RED, GREEN | BLUE, GREEN | RED | YELLOW));
            Assert.AreEqual(expected, Reduce(model, Difficulty.Hard, Note(0, expert)).Notes[0].NoteMask);
        }

        [Test]
        public void UsesTheFirstShapeIfAllAreHarder()
        {
            var model = Model(KEEP_ALL, Fret(GREEN | RED, GREEN | BLUE));
            Assert.AreEqual(GREEN | RED, Reduce(model, Difficulty.Hard, Note(0, ORANGE)).Notes[0].NoteMask);
        }

        [Test]
        public void HoposNeedTheNoteBeforeThemOnOtherFrets()
        {
            var result = Reduce(KeepMasks(GREEN, RED, YELLOW), Difficulty.Hard,
                Note(0, GREEN, type: GuitarNoteType.Hopo),
                Note(480, RED, type: GuitarNoteType.Hopo),
                Note(960, RED, type: GuitarNoteType.Hopo),
                Note(1440, BLUE),
                Note(1920, YELLOW, type: GuitarNoteType.Hopo),
                Note(2400, YELLOW, type: GuitarNoteType.Tap));
            Assert.AreEqual(new[]
            {
                GuitarNoteType.Strum, GuitarNoteType.Hopo, GuitarNoteType.Strum, GuitarNoteType.Strum, GuitarNoteType.Tap,
            }, result.Notes.Select(note => note.Type));
        }

        [Test]
        public void ChordsAreLinkedAndUseTheLongestSustain()
        {
            var chord = Note(480, GREEN, 120);
            chord.AddChildNote(Note(480, YELLOW, 240));
            var result = Reduce(KeepMasks(GREEN, GREEN | YELLOW), Difficulty.Hard, Note(0, GREEN), chord, Note(960, GREEN));

            var (first, second, third) = (result.Notes[0], result.Notes[1], result.Notes[2]);
            Assert.AreEqual(1, second.ChildNotes.Count);
            Assert.AreSame(second, second.ChildNotes[0].Parent);
            foreach (var note in second.AllNotes)
            {
                Assert.AreSame(first, note.PreviousNote);
                Assert.AreSame(third, note.NextNote);
                Assert.AreEqual(240, note.TickLength);
                Assert.AreEqual(0.25, note.TimeLength, 1e-9);
                Assert.IsFalse(note.IsDisjoint);
            }

            Assert.AreSame(second, first.NextNote);
            Assert.AreSame(second, third.PreviousNote);
        }

        [Test]
        public void SustainsEndWhereTheirFretIsPlayedAgain()
        {
            var result = Reduce(KeepMasks(GREEN, RED), Difficulty.Hard,
                Note(0, GREEN, 1920), Note(480, RED), Note(960, GREEN), Note(1920, RED, 240));
            Assert.AreEqual(new uint[] { 960, 0, 0, 240 }, result.Notes.Select(note => note.TickLength));
            Assert.AreEqual(1, result.Notes[0].TimeLength, 1e-9);
            Assert.AreEqual(new[] { true, false, false, false }, result.Notes.Select(note => note.IsExtendedSustain));
        }

        [Test]
        public void PhrasesMoveToTheRemainingNotes()
        {
            const NoteFlags SP = NoteFlags.StarPower, SP_START = NoteFlags.StarPowerStart, SP_END = NoteFlags.StarPowerEnd;
            const NoteFlags SOLO = NoteFlags.Solo;
            var expert = Expert(
                Note(0, BLUE, flags: SP | SP_START | SOLO | NoteFlags.SoloStart),
                Note(480, GREEN, flags: SP | SOLO | NoteFlags.Tremolo | NoteFlags.LaneStart),
                Note(960, GREEN, flags: SP | SP_END | SOLO | NoteFlags.Tremolo | NoteFlags.LaneEnd),
                Note(1440, GREEN, flags: SP | SP_START | SP_END | SOLO | NoteFlags.SoloEnd),
                Note(1920, BLUE, flags: SP | SP_START | SP_END),
                Note(2400, GREEN, flags: NoteFlags.BigRockEnding),
                Note(2880, BLUE, flags: NoteFlags.CodaEnd));
            expert.Phrases.AddRange(new[]
            {
                Phrase(PhraseType.StarPower, 0, 1440), Phrase(PhraseType.Solo, 0, 1441), Phrase(PhraseType.TremoloLane, 480, 960),
                Phrase(PhraseType.StarPower, 1440, 1920), Phrase(PhraseType.StarPower, 1920, 2400),
                Phrase(PhraseType.BigRockEnding, 2400, 2880),
            });

            var result = Reduce(KeepMasks(GREEN), Difficulty.Hard, expert);
            Assert.AreEqual(new[]
            {
                SP | SP_START | SOLO | NoteFlags.SoloStart,
                SP | SP_END | SOLO,
                SP | SP_START | SP_END | SOLO | NoteFlags.SoloEnd,
                NoteFlags.BigRockEnding | NoteFlags.CodaEnd,
            }, result.Notes.Select(note => note.Flags));
            Assert.AreEqual(new[]
            {
                (PhraseType.StarPower, 0u), (PhraseType.Solo, 0u), (PhraseType.StarPower, 1440u), (PhraseType.BigRockEnding, 2400u),
            }, result.Phrases.Select(phrase => (phrase.Type, phrase.Tick)));
        }

        [Test]
        public void EmptyAndSingleNotePartsWork()
        {
            var model = Model(KEEP_ALL, Fret(GREEN));
            Assert.AreEqual(0, Reduce(model, Difficulty.Easy).Notes.Count);

            var note = Reduce(model, Difficulty.Easy, Note(0, RED)).Notes.Single();
            Assert.AreEqual(GREEN, note.NoteMask);
            Assert.IsNull(note.PreviousNote);
            Assert.IsNull(note.NextNote);
        }

        [Test]
        public void FeaturesMatchThePythonTrainer()
        {
            // Covers a tempo from a .mid, a bar cut short by a new time signature, and open notes in chords
            var sync = new SyncTrack(480);
            sync.Tempos.Add(new TempoChange(120, 0, 0));
            sync.Tempos.Add(new TempoChange(TempoChange.MicroSecondsToBpm(455001), 1, 960));
            sync.Tempos.Add(new TempoChange(98.765, 2, 2100));
            sync.TimeSignatures.Add(new TimeSignatureChange(4, 4, 0, 0, 0, 0, 0, 0));
            sync.TimeSignatures.Add(new TimeSignatureChange(7, 8, 0, 1920, 0, 0, 0, 0));
            var notes = Expert(Note(0, GREEN | RED, 240), Note(480, RED, type: GuitarNoteType.Hopo),
                Note(720, OPEN, type: GuitarNoteType.Tap), Note(960, OPEN | GREEN),
                Note(1100, BLUE, 60, GuitarNoteType.Hopo), Note(2000, GREEN | YELLOW | ORANGE, 480)).Notes;

            var rows = (float[][]) Type.GetType("YARG.Song.ReductionFeatures, Assembly-CSharp")!.GetMethod("Calculate")!
                .Invoke(null, new object[] { sync, notes });

            Assert.AreEqual(new[]
            {
                0, 0, 5, 2, 0.5f, 0.29166666f, 0.25f, 0.13270862f, 0.455001f, 4, 6, 2, -1, 0, 4, 0, 0, 0, 1, 33,
                1, 0, 0, 0, 0, 1, 3.0213983f, 0.16666667f, 0.33333334f, 0.5f, 0.48875025f, 0, 0, 3, 2, 32, 8, 21, 0,
                0, 4, 0, 4, 0, 4, 0, 4, 0, 4, 0, 4,
            }, rows[3]);
            Assert.AreEqual(new[]
            {
                0, 8, 2, 0.16666667f, 1.875f, 8, 0.8531269f, 8, 0.57573146f, 1, 6, 3, 2, -1, 0, 0, 1, 0, 1, 21,
                1, 0, 1, 0, 1, 0, 3.0213983f, 0.16666667f, 0.33333334f, 0.5f, 0.48875025f, 0, 4, 32, 33, 8, 0, 0, 0,
                0, 4, 0, 0, 0, 4, 0, 0, 0, 4, 0, 0,
            }, rows[5]);
        }

        [TestCase("")]
        [TestCase("{}")]
        [TestCase("{'format':1,'feature_version':1,'model_version':'test'}")]
        [TestCase("{'format':2,'feature_version':1,'keep':" + KEEP_ALL + ",'fret':" + KEEP_ALL + "}")]
        [TestCase("{'format':1,'feature_version':1,'keep':" + KEEP_ALL + ",'fret':{'classes':[1,2,3],'baseline':[0]")]
        [TestCase("{'format':1,'feature_version':1,'keep':" + KEEP_ALL + ",'fret':{'classes':[1,2,3],'baseline':[0],'trees':[]}}")]
        public void DamagedModelsFailToLoad(string model)
        {
            Assert.Throws<TargetInvocationException>(() => Load(model));
        }

        [Test]
        public void MissingModelsFailToLoad()
        {
            var exception = Assert.Throws<TargetInvocationException>(() => LoadFile(Path.GetTempFileName() + ".missing"));
            Assert.IsInstanceOf<FileNotFoundException>(exception.InnerException);
        }

        private static InstrumentDifficulty<GuitarNote> Reduce(string model, Difficulty target, params GuitarNote[] notes) =>
            Reduce(model, target, Expert(notes));

        private static InstrumentDifficulty<GuitarNote> Reduce(string model, Difficulty target,
            InstrumentDifficulty<GuitarNote> expert)
        {
            var chart = new SongChart(480);
            chart.SyncTrack.Tempos.Add(new TempoChange(120, 0, 0));
            chart.SyncTrack.TimeSignatures.Add(new TimeSignatureChange(4, 4, 0, 0, 0, 0, 0, 0));
            return (InstrumentDifficulty<GuitarNote>) Reducer.GetMethod("Reduce")!.Invoke(Load(model),
                new object[] { chart, expert, target });
        }

        private static object Load(string model)
        {
            string path = Path.GetTempFileName();
            try
            {
                File.WriteAllText(path, model.Replace('\'', '"'));
                return LoadFile(path);
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static object LoadFile(string path) => Reducer.GetMethod("Load")!.Invoke(null, new object[] { path });

        private static string Model(string keep, string fret) =>
            $"{{'format':1,'feature_version':1,'model_version':'test','keep':{keep},'fret':{fret}}}";

        private static string Keep(string tree) => $"{{'classes':[0,1],'baseline':[0],'trees':[[{tree}]]}}";

        // Scores the shapes in ascending order
        private static string Fret(params int[] masks) =>
            $"{{'classes':[{string.Join(",", masks)}],'baseline':[{string.Join(",", masks.Select((_, i) => i))}],'trees':[]}}";

        // Keeps only the notes with these Expert masks, and keeps their frets
        private static string KeepMasks(params int[] masks) => Model(
            Keep(CategorySplit(19, string.Join(",", masks), Leaf(1), Leaf(-1))),
            $"{{'classes':[{string.Join(",", masks)}],'baseline':[{string.Join(",", masks.Select(_ => 0))}],'trees':[[" +
            string.Join(",", masks.Select(mask => CategorySplit(19, mask.ToString(), Leaf(1), Leaf(0)))) + "]]}");

        private static string Leaf(double value) => value.ToString();

        private static string Split(int feature, double threshold, string left, string right) =>
            $"{{'feature':[{feature},-1,-1],'value':[{threshold},{left},{right}],'left':[1,0,0],'right':[2,0,0],'categories':{{}}}}";

        private static string CategorySplit(int feature, string categories, string left, string right) =>
            $"{{'feature':[{feature},-1,-1],'value':[0,{left},{right}],'left':[1,0,0],'right':[2,0,0],'categories':{{'0':[{categories}]}}}}";

        private static Phrase Phrase(PhraseType type, uint start, uint end) =>
            new(type, start / 960.0, (end - start) / 960.0, start, end - start);

        private static InstrumentDifficulty<GuitarNote> Expert(params GuitarNote[] notes) =>
            new(Instrument.FiveFretGuitar, Difficulty.Expert, notes.ToList(), new List<Phrase>(), new List<TextEvent>());

        private static GuitarNote Note(uint tick, int mask, uint length = 0, GuitarNoteType type = GuitarNoteType.Strum,
            NoteFlags flags = NoteFlags.None)
        {
            GuitarNote parent = null;
            for (int bit = 0; bit < 7; bit++)
            {
                if ((mask >> bit & 1) == 0)
                {
                    continue;
                }

                var note = new GuitarNote(bit + 1, type, GuitarNoteFlags.None, flags, tick / 960.0, length / 960.0, tick, length);
                if (parent == null)
                {
                    parent = note;
                }
                else
                {
                    parent.AddChildNote(note);
                }
            }

            return parent;
        }
    }
}
