using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Game;
using YARG.Core.Input;
using YARG.Core.Replays;
using YARG.Core.Song;

namespace YARG.Tests.EditMode
{
    /// <summary>
    /// Covers which difficulties are generated and how they are added to a chart, using a fake reducer. The game code
    /// lives in Assembly-CSharp, which test assemblies cannot reference, so it is reached by reflection.
    /// </summary>
    public class AutoDifficultyTests
    {
        private const DifficultyMask LOWER = DifficultyMask.Beginner | DifficultyMask.Easy | DifficultyMask.Medium |
            DifficultyMask.Hard;

        private static readonly Type AutoDifficulty = Type.GetType("YARG.Song.AutoDifficulty, Assembly-CSharp");
        private static readonly Type ReduceDelegate = AutoDifficulty.GetNestedType("Reduce");

        [TestCase(Instrument.FiveFretGuitar, DifficultyMask.Expert, LOWER)]
        [TestCase(Instrument.FiveFretBass, DifficultyMask.Expert, LOWER)]
        [TestCase(Instrument.FiveFretGuitar, DifficultyMask.Expert | DifficultyMask.Medium,
            DifficultyMask.Beginner | DifficultyMask.Easy | DifficultyMask.Hard)]
        [TestCase(Instrument.FiveFretGuitar, DifficultyMask.Expert | DifficultyMask.Easy | DifficultyMask.Beginner,
            DifficultyMask.Medium | DifficultyMask.Hard)]
        [TestCase(Instrument.FiveFretGuitar, DifficultyMask.Hard, DifficultyMask.None)]
        [TestCase(Instrument.FiveFretGuitar, DifficultyMask.None, DifficultyMask.None)]
        [TestCase(Instrument.FiveFretRhythm, DifficultyMask.Expert, DifficultyMask.None)]
        [TestCase(Instrument.ProDrums, DifficultyMask.Expert, DifficultyMask.None)]
        public void OnlyMissingGuitarAndBassDifficultiesAreGenerated(Instrument instrument, DifficultyMask charted,
            DifficultyMask expected)
        {
            var generated = DifficultyMask.None;
            foreach (Difficulty difficulty in Enum.GetValues(typeof(Difficulty)))
            {
                if ((bool) AutoDifficulty.GetMethod("CanGenerate")!.Invoke(null,
                    new object[] { instrument, charted, difficulty }))
                {
                    generated |= difficulty.ToDifficultyMask();
                }
            }

            Assert.AreEqual(expected, generated);
        }

        [Test]
        public void EmptyAndAbsentDifficultiesAreFilled()
        {
            var chart = new SongChart(480);
            Add(chart.FiveFretGuitar, Difficulty.Expert, Note(480));
            Add(chart.FiveFretGuitar, Difficulty.Hard);
            Add(chart.FiveFretRhythm, Difficulty.Expert, Note(480));

            Assert.IsTrue(Fill(chart, FakeReduce));

            foreach (var difficulty in new[] { Difficulty.Beginner, Difficulty.Easy, Difficulty.Medium, Difficulty.Hard })
            {
                Assert.AreEqual(1, chart.FiveFretGuitar.GetDifficulty(difficulty).Notes.Count, difficulty.ToString());
            }

            Assert.IsFalse(chart.FiveFretRhythm.HasDifficulty(Difficulty.Hard));
        }

        [Test]
        public void AuthoredDifficultiesAreKept()
        {
            var chart = new SongChart(480);
            var authored = new[] { Difficulty.Beginner, Difficulty.Easy, Difficulty.Hard, Difficulty.Expert }
                .ToDictionary(difficulty => difficulty, difficulty => Add(chart.FiveFretBass, difficulty, Note(480)));

            Assert.IsTrue(Fill(chart, FakeReduce));

            foreach (var (difficulty, track) in authored)
            {
                Assert.AreSame(track, chart.FiveFretBass.GetDifficulty(difficulty));
            }

            Assert.AreEqual(1, chart.FiveFretBass.GetDifficulty(Difficulty.Medium).Notes.Count);
        }

        [Test]
        public void NothingIsAddedWithoutExpert()
        {
            var chart = new SongChart(480);
            Add(chart.FiveFretGuitar, Difficulty.Expert);
            Add(chart.FiveFretGuitar, Difficulty.Hard, Note(480));

            Assert.IsFalse(Fill(chart, FakeReduce));
            Assert.IsFalse(chart.FiveFretGuitar.HasDifficulty(Difficulty.Easy));
        }

        [Test]
        public void FailureLeavesOnlyThatDifficultyMissing()
        {
            var chart = new SongChart(480);
            Add(chart.FiveFretGuitar, Difficulty.Expert, Note(480));

            Assert.IsTrue(Fill(chart, (song, expert, target) => target == Difficulty.Easy
                ? throw new InvalidOperationException()
                : FakeReduce(song, expert, target)));

            Assert.IsTrue(chart.FiveFretGuitar.HasDifficulty(Difficulty.Medium));
            Assert.IsFalse(chart.FiveFretGuitar.HasDifficulty(Difficulty.Easy));
            Assert.IsFalse(chart.FiveFretGuitar.HasDifficulty(Difficulty.Beginner));
        }

        [Test]
        public void BeginnerIsDerivedFromGeneratedEasy()
        {
            var chart = new SongChart(480);
            var chord = Note(480, length: 960, type: GuitarNoteType.Hopo, flags: NoteFlags.StarPower);
            chord.AddChildNote(Note(480, FiveFretGuitarFret.Red, 960));
            Add(chart.FiveFretGuitar, Difficulty.Expert, chord, Note(960, length: 240));

            // Star power phrases stay as they were, because they decide the other instruments' unisons
            var oldStarPower = new Phrase(PhraseType.StarPower, 9, 1, 4320, 480);
            Add(chart.FiveFretGuitar, Difficulty.Beginner).Phrases.Add(oldStarPower);
            var solo = new Phrase(PhraseType.Solo, 1, 1, 480, 480);

            Fill(chart, (song, expert, target) =>
            {
                var reduced = FakeReduce(song, expert, target);
                reduced.Phrases.Add(solo);
                reduced.Phrases.Add(new Phrase(PhraseType.StarPower, 1, 1, 480, 480));
                return reduced;
            });

            var beginner = chart.FiveFretGuitar.GetDifficulty(Difficulty.Beginner);
            Assert.AreEqual(2, beginner.Notes.Count);
            foreach (var note in beginner.Notes)
            {
                Assert.AreEqual((int) FiveFretGuitarFret.Wildcard, note.Fret);
                Assert.IsTrue(note.IsStrum);
                Assert.IsFalse(note.IsChord);
            }

            var (first, second) = (beginner.Notes[0], beginner.Notes[1]);
            Assert.IsTrue(first.IsStarPower);
            Assert.AreEqual(480, first.TickLength);
            Assert.AreEqual(1, first.TimeLength, 1e-9);
            Assert.AreEqual(240, second.TickLength);
            Assert.AreSame(second, first.NextNote);
            Assert.AreSame(first, second.PreviousNote);
            CollectionAssert.AreEqual(new[] { solo, oldStarPower }, beginner.Phrases);
        }

        [Test]
        public void BeginnerMatchesTheChartLoader()
        {
            const string NOTES = "480 = N 0 960\n480 = N 1 960\n480 = S 2 960\n960 = N 2 240\n1920 = N 7 0\n1920 = N 6 0\n";
            var expected = LoadGuitar($"[EasySingle]\n{{\n{NOTES}}}\n").FiveFretGuitar.GetDifficulty(Difficulty.Beginner);

            var chart = LoadGuitar($"[ExpertSingle]\n{{\n{NOTES}}}\n");
            var empty = chart.FiveFretGuitar.GetDifficulty(Difficulty.Beginner);
            Assert.AreEqual(0, empty.Notes.Count);
            Assert.AreEqual(0, empty.Phrases.Count);

            Assert.IsTrue(Fill(chart, FakeReduce));
            var actual = chart.FiveFretGuitar.GetDifficulty(Difficulty.Beginner);

            static IEnumerable<object> Describe(InstrumentDifficulty<GuitarNote> track) => track.Notes.Select(note =>
                (object) (note.Tick, note.TickLength, note.Time, Math.Round(note.TimeLength, 9), note.NoteMask, note.Type,
                    note.GuitarFlags, note.Flags));
            Assert.AreEqual(3, expected.Notes.Count);
            CollectionAssert.AreEqual(Describe(expected), Describe(actual));
        }

        [TestCase(Instrument.FiveFretGuitar, Difficulty.Expert, false)]
        [TestCase(Instrument.FiveFretGuitar, Difficulty.Hard, true)]
        [TestCase(Instrument.ProDrums, Difficulty.Hard, false)]
        public void ReplayOnGuitarDifficultyWithoutNotesIsRefused(Instrument instrument, Difficulty difficulty,
            bool expected)
        {
            var chart = new SongChart(480);
            Add(chart.FiveFretGuitar, Difficulty.Expert, Note(480));
            Add(chart.FiveFretGuitar, Difficulty.Hard);

            var profile = new YargProfile { CurrentInstrument = instrument, CurrentDifficulty = difficulty };
            var frame = new ReplayFrame(profile, null, null, Array.Empty<GameInput>());
            var replay = new ReplayData(new(), new(), new(), false, new[] { frame }, Array.Empty<double>());
            Assert.AreEqual(expected, AutoDifficulty.GetMethod("IsMissingFrom")!.Invoke(null, new object[] { chart, replay }));
        }

        [Test]
        public void ReplayStyleIsStoredByChecksum()
        {
            var path = Path.Combine(Path.GetTempPath(), $"yarg-scores-{Guid.NewGuid()}.db");
            var databaseType = Type.GetType("YARG.Scores.ScoreDatabase, Assembly-CSharp")!;
            var recordType = Type.GetType("YARG.Scores.AutoDifficultyReplayRecord, Assembly-CSharp")!;
            var container = Type.GetType("YARG.Scores.ScoreContainer, Assembly-CSharp")!;
            var databaseField = container.GetField("_db", BindingFlags.Static | BindingFlags.NonPublic)!;
            var oldDatabase = databaseField.GetValue(null);
            var rockBand = Enum.Parse(Type.GetType("YARG.Song.AutoDifficultyStyle, Assembly-CSharp")!, "RockBand");
            try
            {
                using var database = (IDisposable) Activator.CreateInstance(databaseType, path);
                var (saved, other) = (HashWrapper.Hash(new byte[] { 1 }), HashWrapper.Hash(new byte[] { 2 }));
                var record = Activator.CreateInstance(recordType);
                recordType.GetProperty("ReplayChecksum")!.SetValue(record, saved.HashBytes);
                recordType.GetProperty("Style")!.SetValue(record, rockBand);
                databaseType.GetMethod("InsertAutoDifficultyReplay")!.Invoke(database, new[] { record });

                object Query(HashWrapper hash) =>
                    databaseType.GetMethod("QueryAutoDifficultyReplay")!.Invoke(database, new object[] { hash });
                Assert.AreEqual(rockBand, recordType.GetProperty("Style")!.GetValue(Query(saved)));
                Assert.IsNull(Query(other));

                // Only the model that made the notes can recreate them
                databaseField.SetValue(null, database);
                object GetStyle(HashWrapper hash) =>
                    container.GetMethod("GetAutoDifficultyStyle")!.Invoke(null, new object[] { hash });
                container.GetMethod("RecordAutoDifficultyStyle")!.Invoke(null, new[] { saved, rockBand });
                Assert.AreEqual(rockBand, GetStyle(saved));
                recordType.GetProperty("ModelVersion")!.SetValue(record, "another model");
                databaseType.GetMethod("InsertAutoDifficultyReplay")!.Invoke(database, new[] { record });
                Assert.AreEqual("Off", GetStyle(saved).ToString());
                Assert.AreEqual("Off", GetStyle(other).ToString());
            }
            finally
            {
                databaseField.SetValue(null, oldDatabase);
                File.Delete(path);
            }
        }

        private static SongChart LoadGuitar(string track) => SongChart.FromDotChart(ParseSettings.Default,
            "[Song]\n{\nResolution = 480\n}\n[SyncTrack]\n{\n0 = TS 4\n0 = B 120000\n}\n" + track);

        private static bool Fill(SongChart chart,
            Func<SongChart, InstrumentDifficulty<GuitarNote>, Difficulty, InstrumentDifficulty<GuitarNote>> reduce)
        {
            var method = AutoDifficulty.GetMethod("FillMissing", new[] { typeof(SongChart), ReduceDelegate });
            return (bool) method!.Invoke(null,
                new object[] { chart, Delegate.CreateDelegate(ReduceDelegate, reduce, "Invoke") });
        }

        private static InstrumentDifficulty<GuitarNote> FakeReduce(SongChart chart,
            InstrumentDifficulty<GuitarNote> expert, Difficulty target) =>
            new(expert.Instrument, target, expert.Clone().Notes, new List<Phrase>(), new List<TextEvent>());

        private static InstrumentDifficulty<GuitarNote> Add(InstrumentTrack<GuitarNote> track, Difficulty difficulty,
            params GuitarNote[] notes)
        {
            var result = new InstrumentDifficulty<GuitarNote>(track.Instrument, difficulty, notes.ToList(),
                new List<Phrase>(), new List<TextEvent>());
            track.AddDifficulty(difficulty, result);
            return result;
        }

        private static GuitarNote Note(uint tick, FiveFretGuitarFret fret = FiveFretGuitarFret.Green, uint length = 0,
            GuitarNoteType type = GuitarNoteType.Strum, NoteFlags flags = NoteFlags.None) =>
            new(fret, type, GuitarNoteFlags.None, flags, tick / 480.0, length / 480.0, tick, length);
    }
}
