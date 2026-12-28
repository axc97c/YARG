using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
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

        private static object GuitarType =>
            Enum.Parse(ProductionObjects.Find("YARG.Venue.Characters.VenueCharacter+CharacterType"), "Guitar");

        private static List<CameraCutEvent> Cuts(object show) =>
            (List<CameraCutEvent>) ProductionObjects.Call(show, "CreateCameraCuts");

        /// <summary>A song of 160 seconds that is sung from 20 to 60.</summary>
        private static object Show(string genre, params (double Time, string Name)[] sections)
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

            return Create(chart, genre);
        }

        private static object Create(SongChart chart, string genre) => Activator.CreateInstance(_bandShow, chart,
            Enum.Parse(ProductionObjects.Find("YARG.Song.Genrelizer+BaseGenre"), genre), 7);
    }
}
