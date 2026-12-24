using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using YARG.Core.Chart;
using YARG.Tour;
using YARG.Tour.Tests;

namespace YARG.Tests.EditMode
{
    /// <summary>
    /// Covers what the player reads about a tour during a song and after it, with the real English texts. The texts are
    /// made in Assembly-CSharp, which test assemblies cannot reference, so they are reached by reflection.
    /// </summary>
    public class TourSongTextTests
    {
        private static readonly Type Text = Type.GetType("YARG.Tour.TourSongText, Assembly-CSharp");

        [OneTimeSetUp]
        public void LoadEnglish()
        {
            var json = Newtonsoft.Json.Linq.JObject.Parse(
                File.ReadAllText(Path.Combine(Application.streamingAssetsPath, "lang/en-US.json")));
            Type.GetType("YARG.Localization.LocalizationManager, Assembly-CSharp")!
                .GetMethod("ParseObjectRecursive", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, new object[] { null, json });
        }

        private static string GetStatus(TourRun run, TourObjectiveTracker tracker, double time = 0, float speed = 1) =>
            (string) Text.GetMethod("GetObjectiveStatus")!.Invoke(null, new object[] { run, tracker, time, speed });

        private static TourRun CreateRun(string twist = null)
        {
            var run = TourTestFiles.CreateRun(perks: new[] { "roadie" });
            run.Plan.Twist = twist;
            run.Twists = TourTestFiles.Config.Twists;
            return run;
        }

        /// <summary>
        /// Follows 100 notes, one per second: a solo from 20 to 29, long notes from 50 to 59, and three sections.
        /// </summary>
        private static (TourObjectiveTracker Tracker, List<GuitarNote> Notes) Track(string objective)
        {
            var notes = Enumerable.Range(0, 100).Select(i =>
            {
                var flags = i is >= 20 and < 30 ? NoteFlags.Solo : NoteFlags.None;
                flags |= i == 20 ? NoteFlags.SoloStart : i == 29 ? NoteFlags.SoloEnd : NoteFlags.None;
                flags |= i % 10 == 0 ? NoteFlags.StarPower | NoteFlags.StarPowerStart | NoteFlags.StarPowerEnd : NoteFlags.None;
                bool isLong = i is >= 50 and < 60;
                return new GuitarNote(FiveFretGuitarFret.Green, GuitarNoteType.Strum, GuitarNoteFlags.None, flags, i,
                    isLong ? 0.5 : 0, (uint) i * 960, isLong ? 480u : 0);
            }).ToList();
            var syncTrack = new SyncTrack(480);
            syncTrack.Tempos.Add(new TempoChange(120, 0, 0));
            syncTrack.TimeSignatures.Add(new TimeSignatureChange(4, 4, 0, 0, 0, 0, 0, 0, false));
            var sections = new[] { 0, 30, 60 }.Select(i => new Section("Section", i, (uint) i * 960)).ToList();
            return (new TourObjectiveTracker(TourTestFiles.Config.Objectives.First(other => other.Id == objective), 1, notes,
                syncTrack, sections), notes);
        }

        [TestCase("star-power-frenzy", "Star Power Frenzy: 0 of 5 tips\n0 of 5 activations")]
        [TestCase("full-tank", "Full Tank: 0 of 5 tips\n0 of 2 activations")]
        [TestCase("perfect-timing", "Perfect Timing: 0 of 5 tips\n0 of 5 activations")]
        [TestCase("long-burn", "Long Burn: 0 of 5 tips\n0 of 40 seconds")]
        [TestCase("streakmania", "Streakmania: 0 of 5 tips\n0 of 100 notes in streaks of 50+")]
        [TestCase("clean-sections", "Clean Sections: 0 of 5 tips\n0 of 3 sections at 95%")]
        [TestCase("solo-spot", "Solo Spot: 0 of 5 tips\n0 of 10 notes")]
        [TestCase("shake-it-off", "Shake It Off: 5 of 5 tips\nNo broken streaks")]
        [TestCase("let-it-ring", "Let It Ring: 0 of 5 tips\n0% held so far")]
        [TestCase("light-touch", "Light Touch: 5 of 5 tips\nOverstrums: 0")]
        public void ObjectivesStartWithoutProgress(string objective, string expected)
        {
            Assert.That(GetStatus(CreateRun(), Track(objective).Tracker), Is.EqualTo(expected));
        }

        [Test]
        public void ProgressAndTipsGrowDuringTheSong()
        {
            var (tracker, notes) = Track("streakmania");
            notes.Take(60).ToList().ForEach(note => tracker.HitNote(note, false));
            Assert.That(GetStatus(CreateRun(), tracker), Is.EqualTo("Streakmania: 5 of 5 tips\n60 of 100 notes in streaks of 50+"));
        }

        [Test]
        public void BreaksInTheStreakAreCounted()
        {
            var (tracker, notes) = Track("shake-it-off");
            notes.Take(30).ToList().ForEach(note => tracker.HitNote(note, false));
            tracker.MissNote(notes[30]);
            Assert.That(GetStatus(CreateRun(), tracker), Is.EqualTo("Shake It Off: 0 of 5 tips\nRecovered from 0 of 1 breaks"));
        }

        [Test]
        public void PressNightDoublesTheTips()
        {
            Assert.That(GetStatus(CreateRun("press-night"), Track("light-touch").Tracker),
                Is.EqualTo("Light Touch: 10 of 10 tips\nOverstrums: 0"));
        }

        [Test]
        public void BusiestAndLastPartsCountDown()
        {
            var run = CreateRun();
            var tracker = Track("strong-finish").Tracker;
            Assert.That(tracker.Parts[0].Start, Is.EqualTo(74.25));
            Assert.That(GetStatus(run, tracker, 10.25), Is.EqualTo("Strong Finish: 0 of 5 tips\nStarts in 1:04"));
            Assert.That(GetStatus(run, tracker, 10.25, 2), Is.EqualTo("Strong Finish: 0 of 5 tips\nStarts in 0:32"));
            Assert.That(GetStatus(run, tracker, 79), Is.EqualTo("Strong Finish: 0 of 5 tips\n0 of 25 notes, 0:20 left"));
            Assert.That(GetStatus(run, tracker, 100), Is.EqualTo("Strong Finish: 0 of 5 tips\n0 of 25 notes"));
        }

        [Test]
        public void ResultLeavesOutWhatDidNotMatter()
        {
            var run = CreateRun();
            var result = new TourGigResult
            {
                Objective = run.Plan.Objective, Offer = TourOfferKind.Standard, StarTips = 4, ObjectiveTips = 0, Tips = 4,
                HealthBefore = 80, HealthAfter = 71.2f,
            };
            string objective = run.Objective.Name;
            Assert.That(GetResult(run, result), Is.EqualTo(
                $"Stars +4|{objective} 0|Tips 4| |Health before 80|Health after 72"));

            run = CreateRun("tough-crowd");
            result.Objective = run.Plan.Objective;
            result.Offer = TourOfferKind.Safe;
            result.OfferTips = -1;
            result.PerkTips = 1;
            result.TwistTips = 2;
            result.Tips = 6;
            Assert.That(GetResult(run, result), Is.EqualTo(
                $"Stars +4|{objective} 0|Safe song -1|Perks +1|Tough Crowd +2|Tips 6| |Health before 80|Health after 72"));
        }

        private static string GetResult(TourRun run, TourGigResult result) => string.Join("|",
            ((List<(string Name, string Amount)>) Text.GetMethod("GetResult")!.Invoke(null, new object[] { run, result }))
            .Select(line => $"{line.Name} {line.Amount}"));
    }
}
