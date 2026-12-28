using System;
using System.Collections;
using System.Linq;
using NUnit.Framework;
using YARG.Core;

namespace YARG.Tests.EditMode
{
    /// <summary>
    /// Covers the challenge file format and the rules that turn attempts into progress. Both live in
    /// Assembly-CSharp, which test assemblies cannot reference, so they are reached by reflection, as is Json.NET.
    /// </summary>
    public class ChallengeProgressTests
    {
        private static readonly Type ChallengeType = Type.GetType("YARG.Challenges.Challenge, Assembly-CSharp");
        private static readonly Type Progress = Type.GetType("YARG.Challenges.ChallengeProgress, Assembly-CSharp");
        private static readonly Type Messages = Type.GetType("YARG.Challenges.ChallengeMessages, Assembly-CSharp");
        private static readonly Type Attempt = Type.GetType("YARG.Scores.ChallengeAttempt, Assembly-CSharp");

        private static object Parse(string json, Type type) =>
            Type.GetType("Newtonsoft.Json.JsonConvert, Newtonsoft.Json")!
                .GetMethod("DeserializeObject", new[] { typeof(string), typeof(Type) })!
                .Invoke(null, new object[] { json, type });

        private static object Challenge(string limits, int songs = 3)
        {
            string song = "{ \"path\": \"a.sng\", \"notes\": { \"Hard\": 100, \"Expert\": 200 } }";
            return Parse("{ \"id\": \"test\", \"kind\": \"Weekly\", \"start\": \"2026-12-21\", " +
                "\"end\": \"2026-12-27\", \"limits\": { " + limits + " }, " +
                $"\"songs\": [{string.Join(",", Enumerable.Repeat(song, songs))}] }}", ChallengeType);
        }

        private static string Finished(int song, int stars, float percent = .95f, int missed = 0, int seconds = 240,
            string difficulty = "Hard") =>
            $"{{ \"songIndex\": {song}, \"result\": \"Finished\", \"stars\": {stars}, \"notesMissed\": {missed}, " +
            $"\"difficulty\": \"{difficulty}\", \"seconds\": {seconds}, " +
            $"\"percent\": {percent.ToString(System.Globalization.CultureInfo.InvariantCulture)} }}";

        private static string Failed(int song, int seconds = 60) =>
            $"{{ \"songIndex\": {song}, \"result\": \"Failed\", \"difficulty\": \"Hard\", \"seconds\": {seconds} }}";

        private static string Quit(int song) => $"{{ \"songIndex\": {song}, \"difficulty\": \"Hard\", \"seconds\": 30 }}";

        private static object Evaluate(object challenge, params string[] attempts)
        {
            var list = (IList) Parse("[" + string.Join(",", attempts) + "]", Attempt.MakeArrayType());
            for (int i = 0; i < list.Count; i++)
            {
                Attempt.GetProperty("Id")!.SetValue(list[i], i + 1);
            }

            return Progress.GetMethod("Evaluate")!.Invoke(null, new[] { challenge, list });
        }

        private static T Get<T>(object progress, string property) => (T) Progress.GetProperty(property)!.GetValue(progress);

        private static void AssertState(object progress, bool ended, bool goalMet, int nextSong)
        {
            Assert.AreEqual(ended, Get<bool>(progress, "Ended"), "Ended");
            Assert.AreEqual(goalMet, Get<bool>(progress, "GoalMet"), "GoalMet");
            Assert.AreEqual(nextSong, Get<int>(progress, "NextSong"), "NextSong");
        }

        [Test]
        public void ARunThatWentOnInTwoCopiesOfTheGameCountsOnce()
        {
            var challenge = Challenge("\"run\": true, \"strikes\": 2");
            var progress = Evaluate(challenge, Finished(0, 5), Failed(1), Finished(0, 3), Failed(1), Finished(2, 4));
            Assert.AreEqual(1, Get<int>(progress, "StrikesUsed"));
            Assert.AreEqual(9, Get<int>(progress, "Stars"));
            AssertState(progress, true, true, -1);
        }

        /// <summary>The state of a challenge with run 1, played first, and run 2.</summary>
        private static void AssertRun(int expected, string limits, params (int Run, int Minute, bool Passed)[] attempts)
        {
            static string Time(int minute) => $"\"StartedAt\": \"2026-12-24T12:{minute:00}:00\"";
            var tracker = Type.GetType("YARG.Challenges.ChallengeTracker, Assembly-CSharp");
            var run = Type.GetType("YARG.Scores.ChallengeRun, Assembly-CSharp");
            var listType = typeof(System.Collections.Generic.List<>);
            int song = 0;
            var saved = Parse("[" + string.Join(",", attempts.Select(attempt => $"{{ \"RunId\": {attempt.Run}, {Time(attempt.Minute)}, " +
                $"\"SongIndex\": {attempts.Take(song++).Count(other => other.Run == attempt.Run)}, \"Stars\": 4, " +
                $"\"Result\": \"{(attempt.Passed ? "Finished" : "Failed")}\", \"Difficulty\": \"Hard\" }}")) + "]",
                listType.MakeGenericType(Attempt));
            var runs = Parse($"[{{ \"Id\": 1, {Time(1)} }}, {{ \"Id\": 2, {Time(10)} }}]", listType.MakeGenericType(run));
            var status = tracker!.GetMethod("CreateStatus", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                .Invoke(null, new[] { Challenge(limits), saved, runs, null });
            Assert.AreEqual(expected, run!.GetProperty("Id")!.GetValue(status.GetType().GetField("Run").GetValue(status)));
        }

        [Test]
        public void OfRunsFromTwoCopiesTheOnePlayedLastCounts()
        {
            AssertRun(2, "\"run\": true", (1, 1, true), (2, 10, false));
            AssertRun(1, "\"run\": true", (1, 1, true), (2, 10, false), (1, 20, true));
        }

        [Test]
        public void WhenOneRunIsAllowedALostOneLeavesTheOther()
        {
            AssertRun(1, "\"run\": true, \"oneShot\": true", (1, 1, true), (2, 10, false));
            AssertRun(2, "\"run\": true, \"oneShot\": true", (1, 1, false), (2, 10, false));
        }

        [Test]
        public void OpenChallengeCountsBestStarsPerSong()
        {
            var challenge = Challenge("\"stars\": 12");
            var progress = Evaluate(challenge, Finished(0, 3), Finished(0, 5), Finished(0, 4), Finished(2, 4), Failed(1));
            Assert.AreEqual(9, Get<int>(progress, "Stars"));
            AssertState(progress, false, false, 1);

            progress = Evaluate(challenge, Finished(0, 5), Finished(2, 4), Failed(1), Finished(1, 3));
            AssertState(progress, false, true, -1);
        }

        [Test]
        public void TheDifficultyOfASongIsThatOfItsBestStars()
        {
            var progress = Evaluate(Challenge("\"stars\": 12"), Finished(0, 3, difficulty: "Expert"), Finished(0, 5, difficulty: "Medium"),
                Finished(2, 4, difficulty: "Expert"), Finished(2, 4, difficulty: "Hard"));
            var best = Get<Array>(progress, "BestAttempts");
            Assert.AreEqual(Difficulty.Medium, Attempt.GetProperty("Difficulty")!.GetValue(best.GetValue(0)));
            Assert.IsNull(best.GetValue(1));
            Assert.AreEqual(Difficulty.Expert, Attempt.GetProperty("Difficulty")!.GetValue(best.GetValue(2)));
        }

        /// <summary>The difficulty shown for a challenge that is completed or not, with every attempt in run 1 or 2.</summary>
        private static object CompletedOn(string limits, bool completed, params (int Run, int Song, string Difficulty)[] attempts)
        {
            var tracker = Type.GetType("YARG.Challenges.ChallengeTracker, Assembly-CSharp");
            var run = Type.GetType("YARG.Scores.ChallengeRun, Assembly-CSharp");
            var completion = Type.GetType("YARG.Scores.ChallengeCompletion, Assembly-CSharp");
            var listType = typeof(System.Collections.Generic.List<>);
            int minute = 10;
            var saved = Parse("[" + string.Join(",", attempts.Select(attempt => $"{{ \"RunId\": {attempt.Run}, " +
                $"\"StartedAt\": \"2026-12-24T12:{minute++}:00\", \"SongIndex\": {attempt.Song}, \"Stars\": 4, " +
                $"\"Result\": \"Finished\", \"Difficulty\": \"{attempt.Difficulty}\" }}")) + "]", listType.MakeGenericType(Attempt));
            var runs = Parse("[{ \"Id\": 1 }, { \"Id\": 2 }]", listType.MakeGenericType(run));
            var status = tracker!.GetMethod("CreateStatus", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                .Invoke(null, new[] { Challenge(limits, 2), saved, runs, completed ? Activator.CreateInstance(completion!) : null });
            return status.GetType().GetField("CompletedOn").GetValue(status);
        }

        [Test]
        public void ACompletedChallengeHasTheLowestDifficultyOfItsSongs()
        {
            Assert.AreEqual(Difficulty.Medium, CompletedOn("\"stars\": 8", true, (0, 0, "Expert"), (0, 1, "Medium")));
            Assert.AreEqual(Difficulty.Expert, CompletedOn("\"stars\": 8", true, (0, 0, "Expert"), (0, 1, "Medium"), (0, 1, "Expert")));
            Assert.IsNull(CompletedOn("\"stars\": 8", false, (0, 0, "Expert")));
        }

        [Test]
        public void ALaterRunDoesNotHideTheDifficultyOfTheCompletedOne()
        {
            Assert.AreEqual(Difficulty.Hard, CompletedOn("\"run\": true", true, (1, 0, "Hard"), (1, 1, "Hard"), (2, 0, "Easy")));
            Assert.AreEqual(Difficulty.Expert,
                CompletedOn("\"run\": true", true, (1, 0, "Hard"), (1, 1, "Hard"), (2, 0, "Expert"), (2, 1, "Expert")));
        }

        [Test]
        public void FiveStarGoalCountsSongsNotTries()
        {
            var challenge = Challenge("\"fiveStarSongs\": 2");
            AssertState(Evaluate(challenge, Finished(0, 5), Finished(0, 5)), false, false, 1);
            AssertState(Evaluate(challenge, Finished(0, 5), Finished(2, 5)), false, true, 1);
        }

        [Test]
        public void ClimbUsesARetryForEachFailedOrQuitSong()
        {
            var challenge = Challenge("\"run\": true, \"retries\": 2");
            var progress = Evaluate(challenge, Finished(0, 3), Failed(1), Quit(1));
            Assert.AreEqual(2, Get<int>(progress, "RetriesUsed"));
            AssertState(progress, false, false, 1);
            AssertState(Evaluate(challenge, Finished(0, 3), Failed(1), Quit(1), Failed(1)), true, false, -1);
            AssertState(Evaluate(challenge, Finished(0, 3), Failed(1), Finished(1, 3), Finished(2, 1)), true, true, -1);
        }

        [Test]
        public void StrikesSkipSongsUntilTheLastOne()
        {
            var challenge = Challenge("\"run\": true, \"accuracy\": 90, \"strikes\": 3", 5);
            var progress = Evaluate(challenge, Finished(0, 4, .9f), Finished(1, 4, .899f), Failed(2));
            Assert.AreEqual(2, Get<int>(progress, "StrikesUsed"));
            Assert.AreEqual(2, Get<int>(progress, "LastSong"));
            AssertState(progress, false, false, 3);
            AssertState(Evaluate(challenge, Finished(0, 4), Finished(1, 4, .5f), Failed(2), Quit(3)), true, false, -1);
            AssertState(Evaluate(challenge, Finished(0, 4), Finished(1, 4, .5f), Failed(2), Finished(3, 4), Finished(4, 4)),
                true, true, -1);
        }

        [Test]
        public void MissBudgetIsSharedAndDependsOnDifficulty()
        {
            var challenge = Challenge("\"run\": true, \"missPercent\": 6");
            var budget = Progress.GetMethod("GetMissBudget");
            Assert.AreEqual(18, budget!.Invoke(null, new[] { challenge, Difficulty.Hard }));
            Assert.AreEqual(36, budget.Invoke(null, new[] { challenge, Difficulty.Expert }));

            AssertState(Evaluate(challenge, Finished(0, 4, missed: 10), Finished(1, 4, missed: 8)), false, false, 2);
            AssertState(Evaluate(challenge, Finished(0, 4, missed: 10), Finished(1, 4, missed: 9)), true, false, -1);
            // Going over on the last song still loses the run.
            AssertState(Evaluate(challenge, Finished(0, 4, missed: 9), Finished(1, 4, missed: 9), Finished(2, 4, missed: 1)),
                true, false, -1);
        }

        [Test]
        public void RunWithoutSecondChancesEndsOnAFail()
        {
            var challenge = Challenge("\"run\": true, \"noStarPower\": true");
            AssertState(Evaluate(challenge), false, false, 0);
            AssertState(Evaluate(challenge, Finished(0, 1), Quit(1)), true, false, -1);
            AssertState(Evaluate(challenge, Finished(0, 1), Finished(1, 1), Finished(2, 1)), true, true, -1);
        }

        /// <summary>A finished attempt with everything a checklist can ask for.</summary>
        private static string Played(int song, int stars, int streak = 50, string speed = "1", int score = 1000,
            string best = "2000", string percent = "0.9") =>
            $"{{ \"songIndex\": {song}, \"result\": \"Finished\", \"stars\": {stars}, \"streak\": {streak}, " +
            $"\"speed\": {speed}, \"score\": {score}, \"previousBest\": {best}, \"percent\": {percent} }}";

        private static object Checklist(int needed, params string[] goals)
        {
            string song = "{ \"path\": \"a.sng\" }";
            return Parse($"{{ \"id\": \"test\", \"limits\": {{ \"goals\": {needed} }}, \"songs\": [{song}, {song}, {song}], " +
                $"\"goals\": [{string.Join(",", goals.Select(goal => "{ \"text\": \"x\"" + goal + " }"))}] }}", ChallengeType);
        }

        [Test]
        public void OneSongCanTickSeveralGoals()
        {
            var challenge = Checklist(3, ", \"songs\": [0, 1], \"stars\": 4", ", \"songs\": [1], \"stars\": 4",
                ", \"songs\": [2]", ", \"streak\": 200");
            var progress = Evaluate(challenge, Played(1, 4));
            CollectionAssert.AreEqual(new[] { true, true, false, false }, Get<bool[]>(progress, "GoalsDone"));
            Assert.AreEqual(2, Get<int>(progress, "NewGoals"));
            Assert.IsFalse(Get<bool>(progress, "GoalMet"));

            // Only what the latest song added is new, and nothing done is lost.
            progress = Evaluate(challenge, Played(1, 4), Played(2, 1));
            Assert.AreEqual(1, Get<int>(progress, "NewGoals"));
            Assert.IsTrue(Get<bool>(progress, "GoalMet"));

            Assert.AreEqual(0, Get<int>(Evaluate(challenge, Failed(2), Quit(2)), "GoalCount"));
        }

        [TestCase(", \"stars\": 4", "3, 50", false)]
        [TestCase(", \"accuracy\": 90", "3, 50", true)]
        [TestCase(", \"accuracy\": 91", "3, 50", false)]
        [TestCase(", \"streak\": 51", "3, 50", false)]
        [TestCase(", \"streak\": 50", "3, 50", true)]
        public void GoalTargetsAreChecked(string goal, string attempt, bool reached)
        {
            int[] values = attempt.Split(',').Select(int.Parse).ToArray();
            Assert.AreEqual(reached, Get<bool>(Evaluate(Checklist(1, goal), Played(0, values[0], values[1])), "GoalMet"));
        }

        [Test]
        public void GoalsKnowSpeedAndEarlierScores()
        {
            var speed = Checklist(1, ", \"speed\": 1.1");
            Assert.IsFalse(Get<bool>(Evaluate(speed, Played(0, 3)), "GoalMet"));
            Assert.IsTrue(Get<bool>(Evaluate(speed, Played(0, 3, speed: "1.1")), "GoalMet"));

            var newSong = Checklist(1, ", \"newSong\": true");
            Assert.IsFalse(Get<bool>(Evaluate(newSong, Played(0, 3)), "GoalMet"));
            Assert.IsTrue(Get<bool>(Evaluate(newSong, Played(0, 3, best: "null")), "GoalMet"));

            var beatBest = Checklist(1, ", \"beatBest\": true");
            Assert.IsFalse(Get<bool>(Evaluate(beatBest, Played(0, 3)), "GoalMet"));
            Assert.IsFalse(Get<bool>(Evaluate(beatBest, Played(0, 3, best: "null")), "GoalMet"));
            Assert.IsTrue(Get<bool>(Evaluate(beatBest, Played(0, 3, score: 2001)), "GoalMet"));
        }

        /// <summary>A challenge whose songs carry these values, one per item.</summary>
        private static object Rounds(string limits, params string[] songs) =>
            Parse($"{{ \"id\": \"test\", \"limits\": {{ {limits} }}, " +
                $"\"songs\": [{string.Join(",", songs.Select(song => "{ " + song + " }"))}] }}", ChallengeType);

        [Test]
        public void MasteryRoundsHaveTheirOwnAccuracy()
        {
            var challenge = Rounds("", "\"accuracy\": 85", "\"accuracy\": 95");
            var progress = Evaluate(challenge, Finished(0, 4, .85f), Finished(1, 4, .94f));
            Assert.IsFalse(Get<bool>(progress, "LastPassed"));
            AssertState(progress, false, false, 1);
            // A later miss doesn't undo a round.
            AssertState(Evaluate(challenge, Finished(0, 4, .85f), Finished(1, 4, .95f), Finished(0, 1, .2f)), false, true, -1);
        }

        [Test]
        public void StepUpNeedsFewerStarsOnTheHarderRounds()
        {
            var challenge = Rounds("\"run\": true, \"retries\": 1", "\"minStars\": 4", "\"minStars\": 3, \"harder\": true");
            AssertState(Evaluate(challenge, Finished(0, 3)), false, false, 0);
            AssertState(Evaluate(challenge, Finished(0, 4), Finished(1, 3)), true, true, -1);
            AssertState(Evaluate(challenge, Finished(0, 4), Finished(1, 2), Finished(1, 2)), true, false, -1);
        }

        [Test]
        public void SpeedLadderRepeatsAStepWithTooFewStars()
        {
            var challenge = Challenge("\"run\": true, \"retries\": 2, \"minStars\": 4");
            var progress = Evaluate(challenge, Finished(0, 4), Finished(1, 3));
            Assert.AreEqual(1, Get<int>(progress, "RetriesUsed"));
            AssertState(progress, false, false, 1);
            AssertState(Evaluate(challenge, Finished(0, 4), Finished(1, 3), Finished(1, 5), Finished(2, 4)), true, true, -1);
        }

        [Test]
        public void CountdownAllowsTriesUntilTimeIsUp()
        {
            var challenge = Challenge("\"run\": true, \"minutes\": 16, \"minStars\": 5", 1);
            AssertState(Evaluate(challenge, Finished(0, 4), Failed(0)), false, false, 0);
            AssertState(Evaluate(challenge, Finished(0, 4), Failed(0), Finished(0, 5)), true, true, -1);
            AssertState(Evaluate(challenge, Finished(0, 4), Finished(0, 4), Finished(0, 4), Finished(0, 4)), true, false, -1);
            AssertLeaving(challenge, 0, "None", true, Finished(0, 4));
        }

        [Test]
        public void IronSetCarriesTheMeterAndEndsOnAFail()
        {
            var challenge = Challenge("\"run\": true, \"sharedMeter\": true");
            Assert.IsNull(Get<float?>(Evaluate(challenge), "Meter"));
            string first = Finished(0, 3).TrimEnd(' ', '}') + ", \"meter\": 0.4 }";
            var progress = Evaluate(challenge, first);
            Assert.AreEqual(.4f, Get<float?>(progress, "Meter"));
            AssertState(progress, false, false, 1);
            AssertState(Evaluate(challenge, first, Failed(1)), true, false, -1);
        }

        /// <summary>Checks what quitting <paramref name="song"/> costs, and whether it can be restarted.</summary>
        private static void AssertLeaving(object challenge, int song, string cost, bool canRestart, params string[] earlier)
        {
            object before = Evaluate(challenge, earlier);
            object after = Evaluate(challenge, earlier.Append(Quit(song)).ToArray());
            Assert.AreEqual(cost, Messages.GetMethod("GetLeaveCost")!.Invoke(null, new[] { before, after }).ToString());
            Assert.AreEqual(canRestart, Messages.GetMethod("CanRestart")!.Invoke(null, new[] { challenge, song, after }));
        }

        [Test]
        public void LeavingASongCostsWhatTheRulesSay()
        {
            AssertLeaving(Challenge("\"stars\": 12"), 1, "None", true);

            var retries = Challenge("\"run\": true, \"retries\": 1");
            AssertLeaving(retries, 0, "Retry", true);
            AssertLeaving(retries, 1, "Run", false, Failed(0), Finished(0, 3));

            var strikes = Challenge("\"run\": true, \"strikes\": 2");
            AssertLeaving(strikes, 0, "Strike", false);
            AssertLeaving(strikes, 1, "Run", false, Failed(0));
            // The last song ends the run, but it is still won.
            AssertLeaving(strikes, 2, "Strike", false, Finished(0, 3), Finished(1, 3));

            AssertLeaving(Challenge("\"run\": true, \"noStarPower\": true"), 0, "Run", false);

            var timed = Challenge("\"run\": true, \"minutes\": 5, \"stars\": 9");
            AssertLeaving(timed, 1, "None", true, Finished(0, 3));
            AssertLeaving(timed, 1, "Run", false, Finished(0, 3, seconds: 280));
        }

        [Test]
        public void TimedRunStopsWhenPlayingTimeRunsOut()
        {
            var challenge = Challenge("\"run\": true, \"minutes\": 10, \"stars\": 8");
            var progress = Evaluate(challenge, Finished(2, 4), Failed(0, 100));
            Assert.AreEqual(340, Get<double>(progress, "SecondsPlayed"));
            AssertState(progress, false, false, 0);

            // The song that crosses the limit still counts.
            AssertState(Evaluate(challenge, Finished(2, 4), Failed(0, 100), Finished(0, 4, seconds: 300)), true, true, -1);
            AssertState(Evaluate(challenge, Finished(2, 4), Finished(0, 4)), false, true, 1);
        }

        [TestCase("2026-12-20 23:59", false, false)]
        [TestCase("2026-12-21 00:00", true, true)]
        [TestCase("2026-12-27 23:59", true, true)]
        [TestCase("2026-12-28 00:00", true, false)]
        public void LiveFromFirstToLastDay(string now, bool started, bool live)
        {
            var challenge = Challenge("");
            var date = DateTime.Parse(now, System.Globalization.CultureInfo.InvariantCulture);
            Assert.AreEqual(started, ChallengeType.GetMethod("HasStarted")!.Invoke(challenge, new object[] { date }));
            Assert.AreEqual(live, ChallengeType.GetMethod("IsLive")!.Invoke(challenge, new object[] { date }));
        }
    }
}
