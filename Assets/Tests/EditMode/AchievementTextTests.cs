using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using YARG.Achievements;

namespace YARG.Tests.EditMode
{
    /// <summary>
    /// Covers the wording of the achievement pages, with the real English texts. It lives in Assembly-CSharp, which
    /// test assemblies cannot reference, so it is reached by reflection.
    /// </summary>
    public class AchievementTextTests
    {
        private static readonly Type Text = Type.GetType("YARG.Menu.Achievements.AchievementText, Assembly-CSharp");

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

        private static string Call(string method, params object[] args) => (string) Text.GetMethod(method)!.Invoke(null, args);

        private static AchievementStatus Status(int steps = 1, int unlocked = 0, bool secret = false, double value = 0,
            double target = 1)
        {
            var achievement = new Achievement
            {
                Id = "test", Name = "Name", Text = "Text", Hint = "Hint",
                Group = new AchievementGroup { Name = "Group", Secret = secret },
            };
            for (int i = 1; i <= steps; i++)
            {
                achievement.Steps.Add(new AchievementStep
                {
                    Text = $"Step text {i}",
                    Rule = new AchievementRule { Count = AchievementCount.Songs, Target = target },
                });
            }

            return new AchievementStatus(achievement,
                achievement.Steps.Select(_ => new RuleProgress { Value = value, Target = target }).ToList(),
                Enumerable.Range(0, steps).Select(i => i < unlocked ? new AchievementUnlock { Step = i } : null).ToArray());
        }

        [TestCase(AchievementCount.Songs, null, 23, 50, "23 of 50 songs")]
        [TestCase(AchievementCount.CareerSongs, null, 12, 42, "12 of 42 songs")]
        [TestCase(AchievementCount.Artists, null, 2, 4, "2 of 4 artists")]
        [TestCase(AchievementCount.ChallengeTypes, null, 5, 8, "5 of 8 types")]
        [TestCase(AchievementCount.Plays, null, 7, 10, "7 of 10 times")]
        [TestCase(AchievementCount.Best, "streak", 219, 250, "219 of 250 notes")]
        [TestCase(AchievementCount.Best, "setlistMinutes", 29.99, 60, "29 of 60 minutes")]
        [TestCase(AchievementCount.Best, "starPowerSeconds", 23.4, 30, "23 of 30 seconds")]
        [TestCase(AchievementCount.Best, "kicks", 72.25, 90, "72.2% of 90%")]
        [TestCase(AchievementCount.Total, "score", 8765432.0, 12345678.0, "8,765,432 of 12,345,678 points")]
        [TestCase(AchievementCount.Total, "hammerOns", 1234, 5000, "1,234 of 5,000 hammer-ons")]
        [TestCase(AchievementCount.Best, "year", 2, 3, "2 of 3")]
        public void ProgressSaysWhatIsCounted(AchievementCount count, string stat, double value, double target, string expected)
        {
            Assert.AreEqual(expected, Call("GetProgress", new AchievementRule { Count = count, Stat = stat },
                new RuleProgress { Value = value, Target = target }));
        }

        [Test]
        public void ProgressNeverLooksReachedBeforeItIs()
        {
            Assert.AreEqual("94.9% of 95%", Call("GetProgress", new AchievementRule { Count = AchievementCount.Best, Stat = "accuracy" },
                new RuleProgress { Value = 94.99, Target = 95 }));
            // Something to do once has no numbers worth showing
            Assert.AreEqual("Not done yet", Call("GetProgress", new AchievementRule { Count = AchievementCount.Songs },
                new RuleProgress { Value = 0, Target = 1 }));
        }

        [Test]
        public void ChangeIsTheDifferenceBetweenTheNumbersShown()
        {
            var songs = new AchievementRule { Count = AchievementCount.Songs };
            var points = new AchievementRule { Count = AchievementCount.Total, Stat = "score" };
            var kicks = new AchievementRule { Count = AchievementCount.Best, Stat = "kicks" };
            var streak = new AchievementRule { Count = AchievementCount.Best, Stat = "starPowerSeconds" };
            Assert.AreEqual("+4", Call("GetChange", songs, Progress(19), Progress(23)));
            Assert.AreEqual("+120,000", Call("GetChange", points, Progress(1000), Progress(121000)));
            Assert.AreEqual("+4.9%", Call("GetChange", kicks, Progress(80), Progress(84.96)));
            Assert.AreEqual("", Call("GetChange", streak, Progress(20.1), Progress(20.8)));

            static RuleProgress Progress(double value) => new() { Value = value, Target = 1000000 };
        }

        [Test]
        public void SecretsOnlyShowTheirHint()
        {
            var hidden = Status(secret: true);
            Assert.AreEqual("Secret", Call("GetName", hidden));
            Assert.AreEqual("Hint", Call("GetText", hidden));
            Assert.AreEqual("", Call("GetState", hidden));

            var found = Status(unlocked: 1, secret: true);
            Assert.AreEqual("Name", Call("GetName", found));
            Assert.AreEqual("Step text 1", Call("GetText", found));
        }

        [Test]
        public void TextIsAboutTheNextStep()
        {
            Assert.AreEqual("Step text 1", Call("GetText", Status(3)));
            Assert.AreEqual("Step text 3", Call("GetText", Status(3, 2)));
            Assert.AreEqual("Step text 3", Call("GetText", Status(3, 3)));
            Assert.AreEqual("23 of 50 songs", Call("GetState", Status(3, 2, value: 23, target: 50)));
            Assert.AreEqual("Completed", Call("GetState", Status(3, 3)));
        }

        [Test]
        public void StepsAreOnlyNumberedWhenThereAreMore()
        {
            Assert.AreEqual("Step 2 of 3", Call("GetStep", Status(3), 1));
            Assert.AreEqual("", Call("GetStep", Status(), 0));
        }

        [Test]
        public void CountsAchievementsFromTheirFirstStepOn()
        {
            Assert.AreEqual("2 of 3", Call("GetCount", new List<AchievementStatus> { Status(3), Status(3, 1), Status(1, 1) }));
        }

        [Test]
        public void UnlockSaysWhenWhoAndWithWhat()
        {
            var unlock = new AchievementUnlock
            {
                Date = new DateTime(2026, 12, 24, 20, 0, 0), Players = "Adam, Eva", Song = "Barracuda", Artist = "Heart",
            };
            Assert.AreEqual("24 December 2026  ·  Adam, Eva  ·  Barracuda by Heart", Call("GetUnlock", unlock));
            unlock.Artist = null;
            Assert.AreEqual("24 December 2026  ·  Adam, Eva  ·  Barracuda", Call("GetUnlock", unlock));
            unlock.Players = "";
            unlock.Song = null;
            Assert.AreEqual("24 December 2026", Call("GetUnlock", unlock));
            // A step below the one that was saved
            Assert.AreEqual("", Call("GetUnlock", new object[] { null }));
        }

        [Test]
        public void SubjectIsLeftOutWhenItSaysNothing()
        {
            var tier = new AchievementRule { Count = AchievementCount.TierSongs };
            var progress = new RuleProgress { Value = 3, Target = 5, Subject = "Guitar Hero II: Opening Licks" };
            Assert.AreEqual("Best so far: Guitar Hero II: Opening Licks", Call("GetSubject", tier, progress));
            Assert.AreEqual("Best so far: the week of 21 December 2026", Call("GetSubject",
                new AchievementRule { Count = AchievementCount.Challenges, Within = AchievementWithin.Week },
                new RuleProgress { Value = 3, Target = 7, Subject = "21 December 2026" }));
            // Nothing played: it is just the first in the list
            progress.Value = 0;
            Assert.AreEqual("", Call("GetSubject", tier, progress));
            // The text already names the only career
            progress.Value = 3;
            tier.Careers = new List<string> { "Guitar Hero II" };
            Assert.AreEqual("", Call("GetSubject", tier, progress));
        }

        [Test]
        public void MissingListSaysHowManyOfItAreNeeded()
        {
            var rule = new AchievementRule { Count = AchievementCount.Artists };
            var progress = new RuleProgress
            {
                Value = 1, Target = 2, Done = new[] { "Slayer" }, Missing = new[] { "Anthrax" },
            };
            Assert.AreEqual("Still to do: 1", Call("GetMissingHeading", rule, progress));
            progress.Missing = new[] { "Anthrax", "Megadeth", "Metallica" };
            progress.Target = 3;
            Assert.AreEqual("Still to do: any 2 of these 3", Call("GetMissingHeading", rule, progress));

            // An arbitrary tier when nothing has been played
            Assert.AreEqual("", Call("GetMissingHeading", new AchievementRule { Count = AchievementCount.TierSongs },
                new RuleProgress { Value = 0, Target = 1, Missing = new[] { "Barracuda" } }));
            Assert.AreEqual("", Call("GetMissingHeading", rule, new RuleProgress { Value = 1, Target = 2 }));
        }

        [Test]
        public void ErrorsAreCutOffAfterAFew()
        {
            var errors = new List<string> { "one", "two", "three" };
            Assert.AreEqual("one\ntwo\nthree", Call("GetErrors", errors));
            errors.AddRange(new[] { "four", "five" });
            Assert.AreEqual("one\ntwo\nand 3 more", Call("GetErrors", errors));
        }
    }
}
