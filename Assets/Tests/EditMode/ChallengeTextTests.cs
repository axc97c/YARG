using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using NUnit.Framework;
using UnityEngine;
using YARG.Core.Song;

namespace YARG.Tests.EditMode
{
    /// <summary>
    /// Covers the grouping and wording of the challenge pages, with the real English texts. They live in
    /// Assembly-CSharp, which test assemblies cannot reference, so they are reached by reflection.
    /// </summary>
    public class ChallengeTextTests
    {
        private const string RUN = "\"run\": true, ";

        private static readonly Type ChallengeType = Type.GetType("YARG.Challenges.Challenge, Assembly-CSharp");
        private static readonly Type Status = Type.GetType("YARG.Challenges.ChallengeStatus, Assembly-CSharp");
        private static readonly Type Attempt = Type.GetType("YARG.Scores.ChallengeAttempt, Assembly-CSharp");
        private static readonly Type Run = Type.GetType("YARG.Scores.ChallengeRun, Assembly-CSharp");
        private static readonly Type Text = Type.GetType("YARG.Menu.Challenges.ChallengeText, Assembly-CSharp");

        [OneTimeSetUp]
        public void LoadEnglish()
        {
            var json = Type.GetType("Newtonsoft.Json.Linq.JObject, Newtonsoft.Json")!
                .GetMethod("Parse", new[] { typeof(string) })!
                .Invoke(null, new object[] { File.ReadAllText(Path.Combine(Application.streamingAssetsPath, "lang/en-US.json")) });
            Type.GetType("YARG.Localization.LocalizationManager, Assembly-CSharp")!
                .GetMethod("ParseObjectRecursive", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, new[] { null, json });
        }

        private static object Parse(string json, Type type) =>
            Type.GetType("Newtonsoft.Json.JsonConvert, Newtonsoft.Json")!
                .GetMethod("DeserializeObject", new[] { typeof(string), typeof(Type) })!
                .Invoke(null, new object[] { json, type });

        private static DateTime Date(string text) => DateTime.Parse(text, CultureInfo.InvariantCulture);

        /// <summary>A challenge with all its songs in the library.</summary>
        private static object Challenge(string limits, string kind = "Long", string start = "2026-12-21",
            string end = "2027-01-17", string name = "Test", int songs = 3)
        {
            var challenge = Parse($"{{ \"id\": \"{name}\", \"kind\": \"{kind}\", \"type\": \"Marathon\", \"name\": \"{name}\", " +
                $"\"start\": \"{start}\", \"end\": \"{end}\", \"limits\": {{ {limits} }}, " +
                $"\"songs\": [{string.Join(",", Enumerable.Repeat("{ \"notes\": { \"Hard\": 100 } }", songs))}] }}", ChallengeType);
            var entry = FormatterServices.GetUninitializedObject(typeof(SongEntry).Assembly.GetTypes()
                .First(type => type.IsSubclassOf(typeof(SongEntry)) && !type.IsAbstract));
            GC.SuppressFinalize(entry);
            foreach (var song in (IEnumerable) ChallengeType.GetField("Songs")!.GetValue(challenge))
            {
                song.GetType().GetField("Entry")!.SetValue(song, entry);
            }

            return challenge;
        }

        private static object CreateStatus(object challenge, bool run, string completedAt, params string[] attempts)
        {
            var list = Parse("[" + string.Join(",", attempts) + "]", Attempt.MakeArrayType());
            var status = Activator.CreateInstance(Status);
            Status.GetField("Progress")!.SetValue(status,
                Type.GetType("YARG.Challenges.ChallengeProgress, Assembly-CSharp")!.GetMethod("Evaluate")!
                    .Invoke(null, new[] { challenge, list }));
            Status.GetField("Attempts")!.SetValue(status, attempts.Length);
            if (run)
            {
                Status.GetField("Run")!.SetValue(status, Parse("{ \"id\": 1, \"difficulty\": \"Hard\" }", Run));
            }

            if (completedAt != null)
            {
                Status.GetField("CompletedAt")!.SetValue(status, Date(completedAt));
            }

            return status;
        }

        private static string Finished(int id, int song, int stars, int missed = 0, int seconds = 240) =>
            $"{{ \"id\": {id}, \"songIndex\": {song}, \"result\": \"Finished\", \"stars\": {stars}, \"percent\": 0.95, " +
            $"\"notesMissed\": {missed}, \"seconds\": {seconds}, \"difficulty\": \"Hard\" }}";

        private static string Failed(int id, int song) =>
            $"{{ \"id\": {id}, \"songIndex\": {song}, \"result\": \"Failed\", \"difficulty\": \"Hard\" }}";

        private static string Call(string method, params object[] args) => (string) Text.GetMethod(method)!.Invoke(null, args);

        private static T Field<T>(object obj, string name) => (T) obj.GetType().GetField(name)!.GetValue(obj);

        [Test]
        public void SectionsShowThisWeekAndPastQuarters()
        {
            var challenges = Array.CreateInstance(ChallengeType, 9);
            challenges.SetValue(Challenge("", "Daily", "2026-12-23", "2026-12-23", "tomorrow"), 0);
            challenges.SetValue(Challenge("", "Daily", "2026-12-22", "2026-12-22", "today"), 1);
            challenges.SetValue(Challenge("", "Long", name: "long"), 2);
            challenges.SetValue(Challenge("", "Daily", "2026-12-21", "2026-12-21", "yesterday"), 3);
            challenges.SetValue(Challenge("", "Daily", "2026-12-14", "2026-12-14", "old daily"), 4);
            challenges.SetValue(Challenge("", "Weekly", "2026-12-14", "2026-12-20", "old weekly"), 5);
            challenges.SetValue(Challenge("", "Long", "2026-11-16", "2026-12-13", "old long"), 6);
            // The week belongs to the quarter that holds most of it
            challenges.SetValue(Challenge("", "Daily", "2026-06-30", "2026-06-30", "summer"), 7);
            challenges.SetValue(Challenge("", "Daily", "2025-12-29", "2025-12-29", "first"), 8);

            var arguments = new object[] { challenges, Date("2026-12-22 20:00") };
            var sections = (IEnumerable) Text.GetMethod("GetSections")!.Invoke(null, arguments);
            CollectionAssert.AreEqual(new[]
            {
                "Today: today",
                "Earlier This Week: yesterday",
                "Long Challenges: long",
            }, sections.Cast<object>().Select(Describe));

            var past = Text.GetMethod("GetPast")!.Invoke(null, arguments);
            Assert.AreEqual("Past Challenges: old weekly, old daily, old long, summer, first", Describe(past));
            CollectionAssert.AreEqual(new[]
            {
                "Q4 2026: old weekly, old daily, old long",
                "Week of 14 December 2026: old weekly, old daily",
                "Week of 16 November 2026: old long",
                "Q3 2026: summer",
                "Week of 29 June 2026: summer",
                "Q1 2026: first",
                "Week of 29 December 2025: first",
            }, Parts(past).SelectMany(quarter => Parts(quarter).Prepend(quarter)).Select(Describe));
            Assert.AreEqual("5 challenges\n\nQ4 2026  ·  3 challenges\nQ3 2026  ·  1 challenge\nQ1 2026  ·  1 challenge",
                Call("GetSectionDetails", past, null));
        }

        [Test]
        public void CongratulationsSayResultAttemptsAndTotal()
        {
            var weekly = Challenge("\"stars\": 8");
            Assert.AreEqual("9 of 8 stars, 2 of 3 songs done\n2 attempts\n12 challenges completed so far",
                Call("GetCongratulations", weekly,
                    CreateStatus(weekly, false, "2026-12-22", Finished(1, 0, 5), Finished(2, 1, 4)), 12));

            var single = Challenge("\"stars\": 5", songs: 1);
            Assert.AreEqual("5 of 5 stars, 1 of 1 songs done\n1 attempt\n1 challenge completed so far",
                Call("GetCongratulations", single,
                    CreateStatus(single, false, "2026-12-22", Finished(1, 0, 5)), 1));
        }

        private static IEnumerable<object> Parts(object section) => Field<IEnumerable>(section, "Sections").Cast<object>();

        private static string Describe(object section) => Field<string>(section, "Title") + ": " + string.Join(", ",
            Field<IEnumerable>(section, "Challenges").Cast<object>().Select(challenge => Field<string>(challenge, "Name")));

        [TestCase("\"stars\": 12", "Goal: 12 of 15 stars")]
        [TestCase("\"fiveStarSongs\": 2", "Goal: 5 stars on 2 of 3 songs")]
        [TestCase(RUN + "\"retries\": 3", "Goal: finish all 3 songs, 3 retries for the run")]
        [TestCase(RUN + "\"accuracy\": 90, \"strikes\": 3",
            "Goal: finish all 3 songs, 90% accuracy on each song, 3 strikes end the run")]
        [TestCase(RUN + "\"missPercent\": 6",
            "Goal: finish all 3 songs, no more than 6% of the notes missed, one try per song")]
        [TestCase(RUN + "\"noStarPower\": true", "Goal: finish all 3 songs, no star power, one try per song")]
        [TestCase(RUN + "\"minutes\": 15, \"stars\": 10", "Goal: 10 of 15 stars, in 15 minutes of playing time")]
        public void GoalListsTheLimits(string limits, string expected)
        {
            Assert.AreEqual(expected, Call("GetGoal", Challenge(limits)));
        }

        [TestCase(RUN + "\"sharedMeter\": true",
            "Goal: finish all 3 songs, one crowd meter for all of them, one try per song")]
        [TestCase(RUN + "\"oneShot\": true", "Goal: finish all 3 songs, one try per song, a single attempt, ever")]
        [TestCase("\"goals\": 2", "Goal: any 2 of the 0 goals")]
        public void GoalListsTheNewerLimits(string limits, string expected)
        {
            Assert.AreEqual(expected, Call("GetGoal", Challenge(limits)));
        }

        [Test]
        public void SingleSongAndLadderSayWhatTheyNeed()
        {
            Assert.AreEqual("Goal: finish the song", Call("GetGoal", Challenge("", songs: 1)));

            var countdown = Challenge(RUN + "\"minutes\": 18, \"minStars\": 5", songs: 1);
            Assert.AreEqual("Goal: 5 stars, in 18 minutes of playing time", Call("GetGoal", countdown));
            Assert.AreEqual("Playing it starts a new run", Call("GetRunState", countdown, CreateStatus(countdown, false, null)));
            Assert.AreEqual("Last run: out of time  ·  Playing it starts a new run", Call("GetRunState", countdown,
                CreateStatus(countdown, true, null, Finished(1, 0, 4, seconds: 1100))));

            var ladder = Challenge(RUN + "\"retries\": 1, \"minStars\": 4", songs: 2);
            float speed = 1f;
            foreach (var song in (IEnumerable) ChallengeType.GetField("Songs")!.GetValue(ladder))
            {
                song.GetType().GetField("Speed")!.SetValue(song, speed);
                speed += .05f;
            }

            Assert.AreEqual("Goal: clear all 2 speeds up to 105%, 4 stars at each speed, 1 retry for the run",
                Call("GetGoal", ladder));
            Assert.AreEqual("Run under way on Hard  ·  105% speed is next  ·  0 of 1 retries used", Call("GetRunState", ladder,
                CreateStatus(ladder, true, null, Finished(1, 0, 4))));
            Assert.AreEqual("Last run: ended at 100% speed  ·  Playing it starts a new run", Call("GetRunState", ladder,
                CreateStatus(ladder, true, null, Finished(1, 0, 3), Failed(2, 0))));
        }

        [Test]
        public void RoundsAreCalledRounds()
        {
            var now = Date("2026-12-23");
            var mastery = Challenge("");
            var stepUp = Challenge(RUN + "\"retries\": 5");
            foreach (var challenge in new[] { mastery, stepUp })
            {
                foreach (var song in (IEnumerable) ChallengeType.GetField("Songs")!.GetValue(challenge))
                {
                    song.GetType().GetField("MinStars")!.SetValue(song, 3);
                }
            }

            Assert.AreEqual("Goal: clear all 3 rounds", Call("GetGoal", mastery));
            Assert.AreEqual("1 of 3 rounds", Call("GetStatus", mastery, CreateStatus(mastery, false, null, Finished(1, 0, 3)), now));
            Assert.AreEqual("Goal: clear all 3 rounds, 5 retries for the run", Call("GetGoal", stepUp));
            Assert.AreEqual("Run under way on Hard  ·  round 2 of 3 is next  ·  0 of 5 retries used", Call("GetRunState", stepUp,
                CreateStatus(stepUp, true, null, Finished(1, 0, 3))));
        }

        [Test]
        public void OneShotIsUsedUpOnceItEnds()
        {
            var challenge = Challenge(RUN + "\"oneShot\": true");
            var now = Date("2026-12-23");
            var underWay = CreateStatus(challenge, true, null, Finished(1, 0, 4));
            Assert.AreEqual("In progress", Call("GetStatus", challenge, underWay, now));
            var ended = CreateStatus(challenge, true, null, Failed(1, 0));
            Assert.AreEqual("Failed", Call("GetStatus", challenge, ended, now));
            Assert.AreEqual("Last run: ended at song 1 of 3  ·  Your only attempt is used", Call("GetRunState", challenge, ended));
        }

        [TestCase("2026-12-21", "New")]
        [TestCase("2026-12-22", "26 days left")]
        [TestCase("2027-01-16", "1 day left")]
        [TestCase("2027-01-17", "Last day")]
        [TestCase("2027-01-18", "Not played")]
        public void UntouchedChallengeShowsTimeLeft(string now, string expected)
        {
            var challenge = Challenge("\"stars\": 12");
            Assert.AreEqual(expected, Call("GetStatus", challenge, CreateStatus(challenge, false, null), Date(now)));
        }

        [Test]
        public void StatusShowsHowFarAChallengeIs()
        {
            var now = Date("2026-12-23");
            var stars = Challenge("\"stars\": 12");
            Assert.AreEqual("9/12 stars", Call("GetStatus", stars,
                CreateStatus(stars, false, null, Finished(1, 0, 4), Finished(2, 1, 5)), now));
            Assert.AreEqual("Done", Call("GetStatus", stars, CreateStatus(stars, false, "2026-12-22"), now));

            var fiveStars = Challenge("\"fiveStarSongs\": 2");
            Assert.AreEqual("1 of 2 songs", Call("GetStatus", fiveStars,
                CreateStatus(fiveStars, false, null, Finished(1, 0, 4), Finished(2, 1, 5)), now));

            var run = Challenge(RUN + "\"retries\": 0");
            Assert.AreEqual("In progress", Call("GetStatus", run, CreateStatus(run, true, null, Finished(1, 0, 4)), now));
            Assert.AreEqual("1 attempt", Call("GetStatus", run, CreateStatus(run, true, null, Failed(1, 0)), now));
        }

        [TestCase("2027-01-03", "Ended 17 January  ·  No attempts yet  ·  Completed 3 January")]
        [TestCase("2027-01-18", "Ended 17 January  ·  No attempts yet  ·  Completed 18 January (done late)")]
        public void CompletionAfterTheLastDayIsLate(string completedAt, string expected)
        {
            var challenge = Challenge("");
            Assert.AreEqual(expected, Call("GetState", challenge, CreateStatus(challenge, false, completedAt), Date("2027-02-01")));
        }

        [Test]
        public void RunStateShowsWhatIsLeftOrHowItEnded()
        {
            var climb = Challenge(RUN + "\"retries\": 1");
            Assert.AreEqual("Song 1 starts a new run", Call("GetRunState", climb, CreateStatus(climb, false, null)));
            Assert.AreEqual("Run under way on Hard  ·  song 2 of 3 is next  ·  1 of 1 retries used", Call("GetRunState", climb,
                CreateStatus(climb, true, null, Finished(1, 0, 4), Failed(2, 1))));
            Assert.AreEqual("Last run: ended at song 2 of 3  ·  Song 1 starts a new run", Call("GetRunState", climb,
                CreateStatus(climb, true, null, Finished(1, 0, 4), Failed(2, 1), Failed(3, 1))));
            Assert.AreEqual("Last run: completed  ·  Song 1 starts a new run", Call("GetRunState", climb,
                CreateStatus(climb, true, null, Finished(1, 0, 4), Finished(2, 1, 4), Finished(3, 2, 4))));

            // Going over the budget on a song that was passed still ends the run at that song.
            var misses = Challenge(RUN + "\"missPercent\": 6");
            Assert.AreEqual("Run under way on Hard  ·  song 2 of 3 is next  ·  1 miss left", Call("GetRunState", misses,
                CreateStatus(misses, true, null, Finished(1, 0, 4, 17))));
            Assert.AreEqual("Last run: ended at song 2 of 3  ·  Song 1 starts a new run", Call("GetRunState", misses,
                CreateStatus(misses, true, null, Finished(1, 0, 4, 17), Finished(2, 1, 4, 2))));

            var timed = Challenge(RUN + "\"minutes\": 15, \"stars\": 10");
            Assert.AreEqual("Run under way on Hard  ·  10:55 left", Call("GetRunState", timed,
                CreateStatus(timed, true, null, Finished(1, 2, 4, seconds: 245))));
            Assert.AreEqual("Last run: 4 of 10 stars, 1 of 3 songs done  ·  Any song starts a new run", Call("GetRunState",
                timed, CreateStatus(timed, true, null, Finished(1, 2, 4, seconds: 900))));
        }
    }
}
