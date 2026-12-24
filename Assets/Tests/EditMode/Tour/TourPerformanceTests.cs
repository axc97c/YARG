using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Engine.Guitar;
using YARG.Core.Input;
using static YARG.Tour.Tests.TourTestFiles;

namespace YARG.Tour.Tests
{
    /// <summary>
    /// Plays a made-up song on the real engine: 200 single green notes, four per second, at 120 BPM. So a measure lasts two
    /// seconds and has 8 notes, and the song is 25 measures long.
    /// </summary>
    public class TourPerformanceTests
    {
        private const int    NOTES     = 200;
        private const double NOTE_TIME = 0.25;
        private const uint   NOTE_TICKS = 240;

        private class Song
        {
            /// <summary>The first note of each star power phrase of two notes.</summary>
            public int[] Phrases = { 10, 30, 50, 70, 90, 110, 130, 150 };
            /// <summary>The first and last note of each solo.</summary>
            public (int First, int Last)[] Solos = Array.Empty<(int, int)>();
            public int[] LongNotes = Array.Empty<int>();
            /// <summary>The first note of each section.</summary>
            public int[] Sections = { 0, 50, 100, 150 };
            /// <summary>Notes that are left out, to make the rest busier.</summary>
            public Func<int, bool> Skip = _ => false;

            public HashSet<int> Misses = new();
            /// <summary>Strums just after these notes.</summary>
            public int[] Overstrums = Array.Empty<int>();
            /// <summary>Star power is pressed just after these notes.</summary>
            public int[] Activations = Array.Empty<int>();
            /// <summary>Long notes that are let go halfway.</summary>
            public int[] Dropped = Array.Empty<int>();
        }

        private TourPerformance  _performance;
        private TourGuitarEngine _engine;

        private void Play(TourRun run, Song song)
        {
            var notes = new List<GuitarNote>();
            for (int i = 0; i < NOTES; i++)
            {
                if (song.Skip(i))
                {
                    continue;
                }

                var flags = NoteFlags.None;
                foreach (int phrase in song.Phrases)
                {
                    flags |= i == phrase ? NoteFlags.StarPower | NoteFlags.StarPowerStart : NoteFlags.None;
                    flags |= i == phrase + 1 ? NoteFlags.StarPower | NoteFlags.StarPowerEnd : NoteFlags.None;
                }

                foreach (var (first, last) in song.Solos)
                {
                    flags |= i >= first && i <= last ? NoteFlags.Solo : NoteFlags.None;
                    flags |= i == first ? NoteFlags.SoloStart : NoteFlags.None;
                    flags |= i == last ? NoteFlags.SoloEnd : NoteFlags.None;
                }

                bool isLong = song.LongNotes.Contains(i);
                notes.Add(new GuitarNote(FiveFretGuitarFret.Green, GuitarNoteType.Strum, GuitarNoteFlags.None, flags,
                    i * NOTE_TIME, isLong ? 0.2 : 0, (uint) i * NOTE_TICKS, isLong ? 192u : 0));
            }

            for (int i = 1; i < notes.Count; i++)
            {
                notes[i].PreviousNote = notes[i - 1];
                notes[i - 1].NextNote = notes[i];
            }

            var track = new InstrumentDifficulty<GuitarNote>(Instrument.FiveFretGuitar, Difficulty.Hard, notes,
                new List<Phrase>(), new List<TextEvent>());
            var syncTrack = new SyncTrack(480);
            syncTrack.Tempos.Add(new TempoChange(120, 0, 0));
            syncTrack.TimeSignatures.Add(new TimeSignatureChange(4, 4, 0, 0, 0, 0, 0, 0, false));
            float[] stars = { 0.08f, 0.17f, 0.28f, 0.41f, 0.55f, 0.71f, 0.88f, 1.0f };
            var parameters = new GuitarEngineParameters(new HitWindowSettings(0.1, 0.1, 1.0, false, 0, 1.0, 1.0, 0.15, 0.25),
                4, 0, 0.05, stars, stars, 0.01, 0.01, 0.01, false, true, false, false, true);

            _engine = new TourGuitarEngine(track, syncTrack, parameters, false, run);
            _performance = new TourPerformance(run, _engine, track, syncTrack,
                song.Sections.Select(i => new Section($"Section {i}", i * NOTE_TIME, (uint) i * NOTE_TICKS)).ToList());

            var inputs = new List<(double Time, GuitarAction Action, bool Down)> { (-0.5, GuitarAction.GreenFret, true) };
            void Press(double time, GuitarAction action)
            {
                inputs.Add((time, action, true));
                inputs.Add((time + 0.005, action, false));
            }

            foreach (int i in Enumerable.Range(0, NOTES).Where(i => !song.Skip(i) && !song.Misses.Contains(i)))
            {
                Press(i * NOTE_TIME, GuitarAction.StrumDown);
            }

            foreach (int i in song.Overstrums)
            {
                Press((i + 0.5) * NOTE_TIME, GuitarAction.StrumDown);
            }

            foreach (int i in song.Activations)
            {
                Press((i + 0.2) * NOTE_TIME, GuitarAction.StarPower);
            }

            foreach (int i in song.Dropped)
            {
                inputs.Add((i * NOTE_TIME + 0.1, GuitarAction.GreenFret, false));
                inputs.Add((i * NOTE_TIME + 0.22, GuitarAction.GreenFret, true));
            }

            foreach (var (time, action, down) in inputs.OrderBy(input => input.Time))
            {
                var input = GameInput.Create(time, action, down);
                _engine.QueueInput(ref input);
                _engine.Update(time);
            }

            _engine.Update(NOTES * NOTE_TIME + 1);
        }

        private static TourRun CreateRun(string objective = "streakmania", string[] perks = null, float damage = 1,
            float health = 100, IEnumerable<TourEffect> upgrades = null)
        {
            var run = TourTestFiles.CreateRun("garage-days", perks: new[] { "roadie" }, upgrades: upgrades);
            run.HeldPerks = (perks ?? Array.Empty<string>()).ToList();
            run.Objectives = Config.Objectives;
            run.Plans[0].Objective = objective;
            run.Tour = new TourDefinition { Id = "test", Damage = damage, Stops = run.Tour.Stops };
            run.Health = health;
            run.EnterStop();
            run.StartSong(0);
            return run;
        }

        private static HashSet<int> Range(int first, int count) => Enumerable.Range(first, count).ToHashSet();

        #region Health

        [Test]
        public void MissesCostHealthByTheirShareOfTheSong()
        {
            // 20 of 200 notes is 10%, at 2 health for each percent
            Play(CreateRun(damage: 2), new Song { Misses = Range(20, 20) });
            Assert.That(_performance.Health, Is.EqualTo(80).Within(0.01f));
            Assert.That(_performance.LowestHealth, Is.EqualTo(80).Within(0.01f));
        }

        [Test]
        public void OverstrumsCostNoHealth()
        {
            Play(CreateRun(damage: 5), new Song { Overstrums = new[] { 5, 15, 25 } });
            Assert.That(_engine.EngineStats.Overstrums, Is.EqualTo(3));
            Assert.That(_performance.Health, Is.EqualTo(100));
        }

        [Test]
        public void EmptyHealthIsReportedOnceAndStaysEmpty()
        {
            int empty = 0;
            Play(CreateRun(damage: 20, perks: new[] { "in-the-zone" }), new Song());
            _performance.HealthEmpty += () => empty++;
            var note = new GuitarNote(FiveFretGuitarFret.Green, GuitarNoteType.Strum, GuitarNoteFlags.None, NoteFlags.None, 0, 0, 0, 0);
            for (int i = 0; i < 30; i++)
            {
                _engine.OnNoteMissed(0, note);
            }

            for (int i = 0; i < 60; i++)
            {
                _engine.OnNoteHit(0, note);
            }

            Assert.That(empty, Is.EqualTo(1));
            Assert.That(_performance.Health, Is.EqualTo(0));
            Assert.That(_performance.LowestHealth, Is.EqualTo(0));
        }

        [Test]
        public void SecondWindBringsHealthBackOncePerRun()
        {
            // 50 misses of 2 health each empty it, and the other 10 come after
            var run = CreateRun(damage: 4, perks: new[] { "second-wind" });
            Play(run, new Song { Misses = Range(20, 60) });
            Assert.That(_performance.Revived, Is.True);
            Assert.That(_performance.Health, Is.EqualTo(30).Within(0.01f));

            run.FailSong(_performance.LowestHealth, _performance.Revived);
            run.Retry();
            Play(run, new Song { Misses = Range(20, 60) });
            Assert.That(_performance.Revived, Is.False);
            Assert.That(_performance.Health, Is.EqualTo(0));
        }

        [TestCase("thick-skin", 83)]
        [TestCase("slow-starter", 88)]
        [TestCase("roadie", 80)]
        public void HealthPerksLowerTheDamage(string perk, float health)
        {
            Play(CreateRun(damage: 2, perks: new[] { perk }), new Song { Misses = Range(20, 20) });
            Assert.That(_performance.Health, Is.EqualTo(health).Within(0.01f));
        }

        [Test]
        public void InTheZoneGivesHealthForEvery50Notes()
        {
            // Streaks of 120 and 79
            Play(CreateRun(health: 50, damage: 0, perks: new[] { "in-the-zone" }), new Song { Misses = Range(120, 1) });
            Assert.That(_performance.Health, Is.EqualTo(53));
        }

        [Test]
        public void BrightLightsProtectsDuringStarPower()
        {
            // Half a bar from note 31 on lasts 4 measures, which is 32 notes
            var song = new Song { Activations = new[] { 32 }, Misses = Range(40, 10) };
            Play(CreateRun(damage: 2, perks: new[] { "bright-lights" }), song);
            Assert.That(_performance.Health, Is.EqualTo(100));
            Play(CreateRun(damage: 2), song);
            Assert.That(_performance.Health, Is.EqualTo(90).Within(0.01f));
        }

        [Test]
        public void PowerChordNeedsAFullBar()
        {
            Play(CreateRun(health: 50, perks: new[] { "power-chord" }), new Song { Activations = new[] { 32 } });
            Assert.That(_performance.Health, Is.EqualTo(50));
            Play(CreateRun(health: 50, perks: new[] { "power-chord" }), new Song { Activations = new[] { 72 } });
            Assert.That(_performance.Health, Is.EqualTo(55));
        }

        #endregion

        #region Star power

        [Test]
        public void WarmUpActStartsWithHalfABar()
        {
            Play(CreateRun(perks: new[] { "warm-up-act" }), new Song { Phrases = Array.Empty<int>(), Activations = new[] { 2 } });
            Assert.That(_engine.EngineStats.StarPowerActivationCount, Is.EqualTo(1));
            Play(CreateRun(), new Song { Phrases = Array.Empty<int>(), Activations = new[] { 2 } });
            Assert.That(_engine.EngineStats.StarPowerActivationCount, Is.EqualTo(0));
        }

        [TestCase(null, 0.5f)]
        [TestCase("big-finish", 0.7f)]
        public void BigFinishFillsMore(string perk, float bar)
        {
            Play(CreateRun(perks: perk == null ? null : new[] { perk }), new Song { Phrases = new[] { 10, 30 } });
            Assert.That(_performance.GetStats(false).StarPowerLeft, Is.EqualTo(bar).Within(0.001f));
        }

        [TestCase(null, 8)]
        [TestCase("slow-burn", 8 / 0.75)]
        public void SlowBurnMakesStarPowerLast(string perk, double seconds)
        {
            Play(CreateRun(perks: perk == null ? null : new[] { perk }),
                new Song { Phrases = new[] { 10, 30 }, Activations = new[] { 40 } });
            Assert.That(_engine.EngineStats.TimeInStarPower, Is.EqualTo(seconds).Within(0.05));
            Assert.That(_performance.GetStats(false).StarPowerSeconds, Is.EqualTo(seconds).Within(0.3));
            Assert.That(_engine.EngineStats.IsStarPowerActive, Is.False);
        }

        [Test]
        public void StarPowerWithoutNotesCountsToo()
        {
            Play(CreateRun(), new Song { Phrases = new[] { 10, 30 }, Activations = new[] { 40 }, Skip = i => i is > 42 and < 100 });
            Assert.That(_performance.GetStats(false).StarPowerSeconds, Is.EqualTo(8).Within(0.05));
        }

        [Test]
        public void GoldStarsCountAsFive()
        {
            Play(CreateRun(), new Song { Phrases = _pairs, Activations = new[] { 10, 60, 110, 160 } });
            Assert.That(_engine.EngineStats.Stars, Is.GreaterThan(5));
            Assert.That(_performance.GetStats(false).Stars, Is.EqualTo(5));
        }

        [Test]
        public void SlowBurnAlsoCountsForStarPowerGainedWhileItIsActive()
        {
            Play(CreateRun(perks: new[] { "slow-burn" }), new Song { Phrases = new[] { 10, 30, 50 }, Activations = new[] { 40 } });
            Assert.That(_engine.EngineStats.TimeInStarPower, Is.EqualTo(12 / 0.75).Within(0.05));
        }

        #endregion

        #region Objectives

        /// <summary>Four times two phrases, with enough room after each to use half a bar.</summary>
        private static readonly int[] _pairs = { 2, 6, 50, 54, 100, 104, 150, 154 };

        private double GetResult(string objective, Song song, params string[] perks)
        {
            Play(CreateRun(objective, perks), song);
            return _performance.Objective.Result;
        }

        [Test]
        public void StarPowerFrenzyCountsActivations()
        {
            Assert.That(GetResult("star-power-frenzy", new Song { Phrases = _pairs, Activations = new[] { 10, 60 } }), Is.EqualTo(50));
            Assert.That(GetResult("star-power-frenzy", new Song { Phrases = _pairs, Activations = new[] { 10, 60, 110, 160 } }),
                Is.EqualTo(100));
            Assert.That(_performance.GetStats(false).Activations, Is.EqualTo(4));
            Assert.That(GetResult("star-power-frenzy", new Song()), Is.EqualTo(0));
        }

        [Test]
        public void APhraseAtTheEndCannotBeUsed()
        {
            GetResult("star-power-frenzy", new Song { Phrases = new[] { 10, 30, 50, 198 } });
            Assert.That(_performance.Objective.Total, Is.EqualTo(1));
        }

        [Test]
        public void FullTankNeedsAFullBar()
        {
            Assert.That(GetResult("full-tank", new Song { Activations = new[] { 72 } }), Is.EqualTo(50));
            Assert.That(GetResult("full-tank", new Song { Activations = new[] { 32 } }), Is.EqualTo(0));
        }

        [Test]
        public void PerfectTimingNeedsTheHighestMultiplier()
        {
            // It takes 30 notes
            var song = new Song { Phrases = _pairs, Activations = new[] { 10, 60, 110 } };
            Assert.That(GetResult("perfect-timing", song), Is.EqualTo(50));
            song.Misses = Range(90, 1);
            Assert.That(GetResult("perfect-timing", song), Is.EqualTo(25));
        }

        [Test]
        public void PowerStreakCountsNotesDuringStarPower()
        {
            // Both bars' worth is used completely: 16 measures
            var song = new Song { Activations = new[] { 72, 152 } };
            Assert.That(GetResult("power-streak", song), Is.InRange(70, 100));
            double all = _performance.Objective.Done;
            song.Misses = Range(80, 16);
            GetResult("power-streak", song);
            Assert.That(_performance.Objective.Done, Is.LessThanOrEqualTo(all - 16));
            Assert.That(GetResult("power-streak", new Song()), Is.EqualTo(0));
            Assert.That(GetResult("power-streak", new Song { Phrases = Array.Empty<int>() }), Is.EqualTo(0));
        }

        [Test]
        public void LongBurnCountsTimeInStarPower()
        {
            // Eight phrases give 4 seconds each, and only a bar of them is used
            Assert.That(GetResult("long-burn", new Song { Activations = new[] { 72 } }), Is.GreaterThan(50));
            Assert.That(GetResult("long-burn", new Song { Phrases = new[] { 10, 30 }, Activations = new[] { 40 } }),
                Is.EqualTo(100).Within(1));
        }

        [Test]
        public void StreakmaniaCountsNotesInLongStreaks()
        {
            // Streaks of 60, 40 and 98
            Assert.That(GetResult("streakmania", new Song { Misses = new HashSet<int> { 60, 101 } }), Is.EqualTo(79));
        }

        [Test]
        public void CleanSectionsNeeds95Percent()
        {
            // Sections of 50 notes, so 2 misses are 96% and 3 are 94%
            Assert.That(GetResult("clean-sections", new Song { Misses = new HashSet<int> { 1, 2, 51, 52, 53 } }), Is.EqualTo(75));
            Assert.That(GetResult("clean-sections", new Song { Sections = Array.Empty<int>() }), Is.EqualTo(100));
        }

        [Test]
        public void SpotlightOnlyCountsMarkedSections()
        {
            Assert.That(GetResult("spotlight", new Song { Misses = Range(0, 50) }), Is.EqualTo(100));
            Assert.That(_performance.Objective.Parts.Select(part => part.Start), Is.EqualTo(new[] { 12.5, 37.5 }));
            Assert.That(GetResult("spotlight", new Song { Misses = Range(50, 10) }), Is.EqualTo(50));
        }

        [Test]
        public void SoloSpotCountsNotesInSolos()
        {
            var song = new Song { Solos = new[] { (20, 29), (60, 89) }, Misses = Range(0, 24) };
            Assert.That(GetResult("solo-spot", song), Is.EqualTo(90));
            Assert.That(_performance.Objective.Parts, Has.Count.EqualTo(2));
        }

        [Test]
        public void SoloPercentagesAreKept()
        {
            Play(CreateRun(), new Song { Solos = new[] { (20, 29), (60, 89) }, Misses = Range(20, 4) });
            Assert.That(_performance.GetStats(false).Solos, Is.EqualTo(new[] { 60f, 100f }));
        }

        [Test]
        public void ShowstopperFindsTheBusiest30Seconds()
        {
            // Half the notes are left out before note 60, so the busiest part starts there
            Func<int, bool> skip = i => i < 60 && i % 2 == 1;
            Assert.That(GetResult("showstopper", new Song { Skip = skip, Misses = Range(0, 60) }), Is.EqualTo(100));
            Assert.That(_performance.Objective.Parts[0].Start, Is.EqualTo(15));
            Assert.That(_performance.Objective.Total, Is.EqualTo(121));
            Assert.That(GetResult("showstopper", new Song { Skip = skip, Misses = Range(60, 121) }), Is.EqualTo(0));
        }

        [Test]
        public void StrongFinishCountsTheLastQuarter()
        {
            Assert.That(GetResult("strong-finish", new Song { Misses = Range(0, 140) }), Is.EqualTo(100));
            Assert.That(GetResult("strong-finish", new Song { Misses = Range(150, 25) }), Is.EqualTo(50));
        }

        [Test]
        public void ShakeItOffWants20CleanNotesAfterABreak()
        {
            Assert.That(GetResult("shake-it-off", new Song()), Is.EqualTo(100));
            // Two misses in a row are one break
            Assert.That(GetResult("shake-it-off", new Song { Misses = new HashSet<int> { 50, 51 } }), Is.EqualTo(100));
            Assert.That(GetResult("shake-it-off", new Song { Misses = new HashSet<int> { 50, 60 } }), Is.EqualTo(50));
            Assert.That(GetResult("shake-it-off", new Song { Overstrums = new[] { 50, 60 } }), Is.EqualTo(50));
        }

        [Test]
        public void LetItRingCountsHeldLength()
        {
            var song = new Song { LongNotes = new[] { 10, 20, 30, 40 } };
            Assert.That(GetResult("let-it-ring", song), Is.EqualTo(100).Within(0.1));
            song.Dropped = new[] { 20 };
            Assert.That(GetResult("let-it-ring", song), Is.EqualTo(87.5).Within(1));
            song.Misses = Range(30, 1);
            Assert.That(GetResult("let-it-ring", song), Is.EqualTo(62.5).Within(1));
        }

        [Test]
        public void LightTouchWantsFewOverstrums()
        {
            Assert.That(GetResult("light-touch", new Song { Overstrums = new[] { 5, 15, 25, 35, 45, 55 } }), Is.EqualTo(3));
            Assert.That(_performance.Objective.Share, Is.EqualTo(0.5f).Within(0.001f));
            GetResult("light-touch", new Song());
            Assert.That(_performance.Objective.Share, Is.EqualTo(1));
        }

        [Test]
        public void EasyBriefLowersTheTargets()
        {
            GetResult("strong-finish", new Song(), "easy-brief");
            Assert.That(_performance.Objective.ZeroAt, Is.EqualTo(68).Within(0.001));
            Assert.That(_performance.Objective.FullAt, Is.EqualTo(82.45).Within(0.001));
            GetResult("light-touch", new Song(), "easy-brief");
            Assert.That(_performance.Objective.ZeroAt, Is.EqualTo(5.75).Within(0.001));
        }

        #endregion
    }
}
