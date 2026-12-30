using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using YARG.Core;
using YARG.Core.Chart;

namespace YARG.Tests.EditMode
{
    /// <summary>What the band and cameras do in songs that don't say so themselves.</summary>
    public class BandShowTests
    {
        private static readonly Type _bandShow = ProductionObjects.Find("YARG.Venue.BandShow");

        private const double BEAT = 0.5;
        private const int BEATS = 320;

        [TestCase("Pre-Chorus 2", "PreChorus")]
        [TestCase("Chorus 1a", "Chorus")]
        [TestCase("Guitar Solo", "Solo")]
        [TestCase("Verse 3", "Verse")]
        [TestCase("Main Riff", "Interlude")]
        public void SectionsAreKnownByTheirNames(string name, string part)
        {
            var show = Show("Rock", (0, "Intro"), (40, name), (80, "Outro"));
            Assert.That(ProductionObjects.Call(show, "PartAt", 41.0).ToString(), Is.EqualTo(part));
        }

        [Test]
        public void CamerasCutAtEverySectionAndInBetween()
        {
            var cuts = Cuts(Show("Rock", (0, "Intro"), (20, "Verse"), (60, "Chorus"), (100, "Outro")));
            var times = cuts.Select(cut => cut.Time).ToList();
            Assert.That(times, Is.SupersetOf(new[] { 0.0, 20.0, 60.0, 100.0 }));
            Assert.That(times, Is.Ordered.And.Unique);
            Assert.That(cuts.Take(cuts.Count - 1).Select(cut => cut.TimeLength), Is.All.InRange(1.0, 8.0));
        }

        [Test]
        public void OnlyASingerWhoSingsIsShown()
        {
            var cuts = Cuts(Show("Rock", (0, "Intro"), (20, "Verse"), (60, "Chorus"), (100, "Outro")));
            var singer = cuts.Where(cut => cut.Subject.ToString().StartsWith("Vocals")).ToList();
            Assert.That(singer, Is.Not.Empty);
            Assert.That(singer.Select(cut => cut.Time), Is.All.InRange(18.0, 60.0));
        }

        [Test]
        public void TheSameSongGetsTheSameShow()
        {
            var sections = new[] { (0.0, "Intro"), (20, "Verse"), (60, "Chorus") };
            Assert.That(Cuts(Show("Rock", sections)).Select(cut => cut.Subject),
                Is.EqualTo(Cuts(Show("Rock", sections)).Select(cut => cut.Subject)));
        }

        [TestCase("Rock", 1)]
        [TestCase("Metal", 0)]
        public void TheOthersSingAlongInChorusesButNotInMetal(string genre, int choruses)
        {
            var show = Show(genre, (0, "Intro"), (20, "Verse"), (40, "Chorus"), (60, "Outro"));
            var events = (List<PerformerEvent>) ProductionObjects.Call(show, "CreateSingalongs");
            Assert.That(events.Select(e => (e.Time, e.TimeEnd)), Is.EqualTo(Enumerable.Repeat((40.0, 60.0), choruses)));
        }

        [TestCase(10, true)]   // the intro
        [TestCase(19.8, false)] // about to start
        [TestCase(40, false)]
        [TestCase(80, true)]
        public void TheMicrophoneComesDownInLongPauses(double time, bool silent)
        {
            Assert.That(ProductionObjects.Call(Show("Rock", (0, "Intro")), "IsSilent", time), Is.EqualTo(silent));
        }

        [Test]
        public void SongsWithoutSectionsOrBeatsWork()
        {
            Assert.That(Cuts(Show("Pop")), Is.Not.Empty);
            var empty = Create(new SongChart(480), "Pop");
            Assert.That(Cuts(empty), Is.Empty);
            Assert.That(ProductionObjects.Call(empty, "CreateMoods", GuitarType), Is.Not.Null);
        }

        [Test]
        public void EverybodyMakesFacesThroughoutTheSong()
        {
            var show = Show("Rock", (0, "Intro"), (20, "Verse"), (40, "Guitar Solo"), (100, "Outro"));
            Assert.That(((ICollection) ProductionObjects.Call(show, "CreateMoods", GuitarType)).Count, Is.GreaterThan(8));
        }

        // Half of the moves are for the song's tempo and style
        private const string MOVES = @"# comment
Guitar; Rock; 120; g1
Guitar; Rock; 120; g2
Guitar; Rock; 120; g3
Guitar; Rock; 100; g4
Guitar; Rock; 100; g5
Guitar; Rock; 100; g6
Guitar; Rock; 100; g7
Guitar; Rock; 120; g8
Guitar; Metal; 120; m1
Sing; Rock; 100; s1
Sing; Rock; 120; s2
Sing; Rock; 100; s3
NoSing; Pop; 120; n1
NoSing; Pop; 100; n2
GuitarWait; Rock; 0; gw
BassWait; Rock; 0; bw
Guitar; Metal; 75; own; GHM_james
SingWithGuitar; Metal; 75; sg; GHM_james
SingAtStand; Metal; 100; a1
SingAtStand; Metal; 120; a2
Guitar; Win; 0; g_x_win_kick
Guitar; Win; 0; gsbd_g_guitarist_win_kick
Bass; Win; 0; b_y_win_wave
Bass; Win; 0; b_x_win_kick
Bass; Win; 0; bdgs_b_bassist_win_kick
Drums; Win; 0; d_x_win_kick
Drums; Win; 0; bdgs_d_win_kick
Sing; Win; 0; s_x_win_kick_hand
Sing; Win; 0; gsbd_s_win_kick_hand
SingAtStand; Win; 0; s_x_win_kick
SingAtStand; Win; 0; gsbd_s_win_kick
SingWithGuitar; Win; 0; g_mic_win_wave
Guitar; Lose; 0; g_x_lose
DrumsBreak; Rock; 0; b1
DrumsBreak; Rock; 0; b2
DrumsOutro; Rock; 0; o1
DrumsCount; Rock; 120; count
";

        [Test]
        public void TheBandWinsTogetherAfterTheLastNote()
        {
            var last = new[] { "Guitar", "Bass", "Drums", "Vocals" }.Select(who => AllMoves(who, null).Last()).ToList();
            Assert.That(last.Select(move => move.Time), Is.All.EqualTo(150.0)); // the last ten seconds
            Assert.That(last.Select(move => move.Name.Contains("_x_")).Distinct().Count(), Is.EqualTo(1));
            Assert.That(last.Select(move => move.Name), Has.All.Contain("kick"));
        }

        [TestCase(200, 200)]
        [TestCase(100, 107.7)] // a song that ends with its last note
        public void ThereIsTimeToSeeTheBandWin(double songEnd, double end)
        {
            var show = Create(Song(new[] { 0.0, 100 }), "Rock");
            ProductionObjects.Call(show, "SetSongEnd", songEnd);
            Assert.That(ProductionObjects.GetMember(show, "WinEnd"), Is.EqualTo(end).Within(0.01));
            Assert.That(ProductionObjects.GetMember(show, "WinStart"), Is.EqualTo(Math.Max(end - 10, 100.7)).Within(0.01));
        }

        [Test]
        public void ADrummerCountsInAndOnlyGesturesWhenNothingIsToBeHit()
        {
            var hits = new[] { 4.0, 5, 6, 40, 41, 48, 100 };
            var moves = AllMoves("Drums", null, "Rock", hits);
            Assert.That(moves.Take(3), Is.EqualTo(new[] { (0.0, (string) null), (1.5, "count"), (3.5, (string) null) }));
            for (int i = 0; i < moves.Count - 1; i++)
            {
                if (moves[i].Name is not (null or "count"))
                {
                    double end = moves[i + 1].Time;
                    Assert.That(end - moves[i].Time, Is.InRange(5.99, 12.01));
                    Assert.That(hits, Has.None.InRange(moves[i].Time - 0.5, end + 0.9));
                }
            }

            Assert.That(moves.Where(move => move.Time < 100).Select(move => move.Name), Is.SupersetOf(new[] { "b1", "b2" })
                .And.No.Member("o1"));
            Assert.That(moves.Where(move => move.Time is > 100 and < 150).Select(move => move.Name).Distinct(),
                Is.EquivalentTo(new[] { "o1", null }));
        }

        [Test]
        public void WomenHaveTheirOwnVersions()
        {
            const string ONE_MOVE = "Guitar; Rock; 120; man, woman\nGuitar; Win; 0; g_win\nGuitarWait; Rock; 0; wait\n" +
                "Sing; Rock; 120; s\nNoSing; Rock; 120; n";
            Assert.That(AllMoves("Guitar", null, list: ONE_MOVE, isWoman: true).Select(move => move.Name),
                Is.EqualTo(new[] { "woman", "g_win" }));
            Assert.That(AllMoves("Guitar", null, list: ONE_MOVE).Select(move => move.Name), Is.EqualTo(new[] { "man", "g_win" }));
        }

        [Test]
        public void EveryPartOfASongHasItsMoveAndNobodyDoesTheSame()
        {
            var guitar = Moves("Guitar", null);
            var bass = Moves("Bass", null);
            Assert.That(guitar.Select(move => move.Name).Distinct().Count(), Is.EqualTo(3)); // no quiet part here
            Assert.That(guitar.Concat(bass).Select(move => move.Name), Has.None.StartsWith("m").And.None.EqualTo("own"));
            Assert.That(guitar.Select(move => move.Name).Intersect(bass.Select(move => move.Name)), Is.Empty);
            Assert.That(guitar.Select(move => move.Time), Is.EqualTo(new[] { 0.0, 60, 80, 100 }));
            Assert.That(guitar[3].Name, Is.EqualTo(guitar[0].Name));
        }

        [Test]
        public void ArtistsDoTheirOwnMoves()
        {
            Assert.That(Moves("Guitar", "GHM_james_alt").Select(move => move.Name), Has.Some.EqualTo("own"));
            Assert.That(Moves("Guitar", "GHM_kirk").Select(move => move.Name), Has.None.EqualTo("own"));
        }

        [Test]
        public void ASingerLowersTheMicrophoneInPauses()
        {
            var moves = Moves("Vocals", null);
            Assert.That(moves[0].Name, Does.StartWith("n"));
            Assert.That(moves.Last(move => move.Time <= 40).Name, Does.StartWith("s"));
            Assert.That(moves.Last().Name, Does.StartWith("n"));
        }

        [Test]
        public void AStandStaysForTheWholeSong()
        {
            Assert.That(Moves("Vocals", null, "Metal").Select(move => move.Name), Has.All.StartsWith("a"));
            Assert.That(Moves("Vocals", "GHM_james").Select(move => move.Name), Is.EqualTo(new[] { "sg" }));
        }

        [Test]
        public void CamerasZoomInOnChorusesAndNeverShowMoreThanTheyWould()
        {
            var show = Show("Rock", (0, "Intro"), (20, "Verse"), (40, "Chorus"), (60, "Verse"), (80, "Guitar Solo"), (100, "Outro"));
            var cuts = Cuts(show);
            var zooms = ((IEnumerable) ProductionObjects.Call(show, "CreateZooms", cuts)).Cast<object>().ToList();
            Assert.That(zooms, Has.Count.EqualTo(cuts.Count));
            for (int i = 0; i < cuts.Count; i++)
            {
                var views = Enumerable.Range(0, 31).Select(at => View(zooms[i], cuts[i].Time + at / 10.0)).ToList();
                Assert.That(views, Is.All.InRange(0.8f, 1f));
                if (cuts[i].Time is 40 or 80)
                {
                    Assert.That(views.Max() - views.Min(), Is.GreaterThan(0.05f));
                }
            }

            Assert.That(cuts.Select((cut, i) => View(zooms[i], cut.Time) == View(zooms[i], cut.Time + 3)), Has.Some.True);
        }

        private static float View(object zoom, double time) => (float) ProductionObjects.Call(zoom, "At", time);

        [TestCase(120, 10.0, 5.0)] // as fast as the song
        [TestCase(100, 10.0, 6.0)] // slower or faster, on the beat
        [TestCase(75, 10.0, 4.0)]  // one beat for two of the song's
        public void MovesFollowTheBeat(int tempo, double time, double expected)
        {
            double moved = (double) ProductionObjects.Call(Show("Rock"), "GetMoveTime", tempo, 5.0, time);
            Assert.That(moved, Is.EqualTo(expected).Within(0.001));
        }

        /// <summary>Those during the song.</summary>
        private static List<(double Time, string Name)> Moves(string who, string character, string genre = "Rock") =>
            AllMoves(who, character, genre).SkipLast(1).ToList();

        private static List<(double Time, string Name)> AllMoves(string who, string character, string genre = "Rock",
            double[] hits = null, string list = MOVES, bool isWoman = false)
        {
            var show = Create(Song(hits ?? Array.Empty<double>(), (0, "Verse"), (60, "Chorus"), (80, "Guitar Solo"),
                (100, "Verse 2")), genre);
            ProductionObjects.Call(show, "SetSongEnd", BEATS * BEAT);
            var all = ProductionObjects.Call(ProductionObjects.Find("YARG.Venue.BandMove"), "Parse", list);
            var type = Enum.Parse(ProductionObjects.Find("YARG.Venue.Characters.VenueCharacter+CharacterType"), who);
            var moves = (IEnumerable) ProductionObjects.Call(show, "CreateMoves", type, character, isWoman, all);
            return moves.Cast<object>().Select(move =>
            {
                object played = ProductionObjects.GetMember(move, "Item2");
                return ((double) ProductionObjects.GetMember(move, "Item1"),
                    played == null ? null : (string) ProductionObjects.GetMember(played, "Name"));
            }).ToList();
        }

        private static object GuitarType =>
            Enum.Parse(ProductionObjects.Find("YARG.Venue.Characters.VenueCharacter+CharacterType"), "Guitar");

        private static List<CameraCutEvent> Cuts(object show) =>
            (List<CameraCutEvent>) ProductionObjects.Call(show, "CreateCameraCuts");

        private static object Show(string genre, params (double Time, string Name)[] sections) =>
            Create(Song(Array.Empty<double>(), sections), genre);

        /// <summary>A song of 160 seconds that is sung from 20 to 60, with drums at the times.</summary>
        private static SongChart Song(double[] hits, params (double Time, string Name)[] sections)
        {
            var chart = new SongChart(480);
            for (int i = 0; i < BEATS; i++)
            {
                chart.SyncTrack.Beatlines.Add(new Beatline(i % 4 == 0 ? BeatlineType.Measure : BeatlineType.Strong, i * BEAT,
                    (uint) i * 480));
            }

            foreach (var (time, name) in sections)
            {
                chart.Sections.Add(new Section(name, time, (uint) (time / BEAT * 480)));
            }

            for (double time = 20; time < 60; time += 2)
            {
                var lyric = new LyricEvent(LyricSymbolFlags.None, "la", time, 0);
                chart.Lyrics.Phrases.Add(new LyricsPhrase(time, 2, 0, 0, new List<LyricEvent> { lyric }));
            }

            var drums = new InstrumentDifficulty<DrumNote>(Instrument.ProDrums, Difficulty.Expert);
            drums.Notes.AddRange(hits.Select(time => new DrumNote(FourLaneDrumPad.RedDrum, DrumNoteType.Neutral,
                DrumNoteFlags.None, NoteFlags.None, time, (uint) (time / BEAT * 480))));
            chart.ProDrums.AddDifficulty(Difficulty.Expert, drums);
            return chart;
        }

        private static object Create(SongChart chart, string genre) => Activator.CreateInstance(_bandShow, chart,
            Enum.Parse(ProductionObjects.Find("YARG.Song.Genrelizer+BaseGenre"), genre), 7);
    }
}
