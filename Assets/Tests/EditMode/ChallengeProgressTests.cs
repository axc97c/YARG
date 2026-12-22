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

        private static string Finished(int song, int stars, float percent = .95f, int missed = 0, int seconds = 240) =>
            $"{{ \"songIndex\": {song}, \"result\": \"Finished\", \"stars\": {stars}, \"notesMissed\": {missed}, " +
            $"\"difficulty\": \"Hard\", \"seconds\": {seconds}, " +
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
