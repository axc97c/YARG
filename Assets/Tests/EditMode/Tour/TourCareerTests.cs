using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;
using YARG.Core;
using static YARG.Tour.Tests.TourTestFiles;

namespace YARG.Tour.Tests
{
    public class TourCareerTests
    {
        private static TourCareer CreateCareer(int fans = 0)
        {
            var career = new TourCareer(Config, new TourProfile(), Array.Empty<TourRun>());
            if (fans > 0)
            {
                career.Profile.Goals["old"] = new List<int> { fans };
            }

            return career;
        }

        /// <summary>A finished run with this many tips, that reaches no goals by itself.</summary>
        private static TourRun CreateFinished(int tips, string tour = "garage-days", Difficulty difficulty = Difficulty.Hard)
        {
            var run = CreateRun(tour, difficulty: difficulty);
            PlayUntil(run, TourPhase.Ended, run => CreateStats(run, 3, 0));
            run.TipsEarned = tips;
            int medals = Config.Rules.Medals.Where((_, i) => tips >= run.Tour.GetMedalTips(Config.Rules, i)).Count();
            run.Medal = medals == 0 ? null : Config.Rules.Medals[medals - 1].Id;
            return run;
        }

        [Test]
        public void RanksNeedMoreFansEachTime()
        {
            foreach (var (fans, rank, next) in new (int, int, int?)[]
                { (0, 0, 80), (79, 0, 80), (80, 1, 240), (560, 4, 720), (3299, 19, 3300), (9999, 20, null) })
            {
                var career = CreateCareer(fans);
                Assert.That((career.Rank, career.NextRankFans), Is.EqualTo((rank, next)));
            }
        }

        /// <summary>Without the tours of the original games.</summary>
        private static string[] GetOpen(TourCareer career) =>
            career.Config.Tours.Where(tour => tour.Group == null && career.IsOpen(tour)).Select(tour => tour.Id).ToArray();

        private static string[] Finish(TourCareer career, string tour) =>
            career.AddRun(CreateFinished(0, tour)).OpenedTours.Select(opened => opened.Id).ToArray();

        [Test]
        public void TheThirdTourOpensAfterTheFirstTwoHoweverManyFansThereAre()
        {
            foreach (int fans in new[] { 0, 9999 })
            {
                var career = CreateCareer(fans);
                var third = Config.Tours.First(tour => tour.Id == "highway-61");
                Assert.That(GetOpen(career), Is.EqualTo(new[] { "garage-days", "local-heroes" }));
                Assert.That(career.GetToursToFinish(third).Select(tour => tour.Id), Is.EqualTo(new[] { "garage-days", "local-heroes" }));

                Assert.That(Finish(career, "local-heroes"), Is.Empty);
                Assert.That(career.GetToursToFinish(third).Select(tour => tour.Id), Is.EqualTo(new[] { "garage-days" }));
                Assert.That(Finish(career, "garage-days"), Contains.Item("highway-61"));
            }
        }

        [TestCase(0, 3)]
        [TestCase(400, 4)]
        [TestCase(560, 5)]
        [TestCase(880, 6)]
        [TestCase(1200, 7)]
        [TestCase(1540, 8)]
        public void LaterToursOpenByRank(int fans, int open)
        {
            var career = CreateCareer(fans);
            career.Runs.Add(CreateFinished(0));
            career.Runs.Add(CreateFinished(0, "local-heroes"));
            Assert.That(GetOpen(career), Has.Length.EqualTo(open));
        }

        [Test]
        public void TheHallOfFameOpensAfterWorldTour() =>
            Assert.That(Finish(CreateCareer(), "world-tour"), Contains.Item("hall-of-fame"));

        [Test]
        public void AFinishedTourStaysOpenWhenTheFilesChange()
        {
            var career = CreateCareer();
            career.Runs.Add(CreateFinished(0, "west-coast"));
            Assert.That(GetOpen(career), Is.EqualTo(new[] { "garage-days", "local-heroes", "west-coast" }));
        }

        [Test]
        public void EveryRunPaysAFanPerTip()
        {
            var career = CreateCareer();
            var run = CreateRun("garage-days", perks: new[] { "roadie" });
            Play(run, CreateStats(run, 3, 0));
            run.GiveUp();
            var rewards = career.AddRun(run);

            Assert.That((run.Fans.Tips, run.Fans.Finish, run.Fans.Medals), Is.EqualTo((run.TipsEarned, 0, 0)));
            Assert.That(career.Fans, Is.EqualTo(rewards.FansAfter));
        }

        [Test]
        public void FinishAndMedalFansArePaidOnce()
        {
            var career = CreateCareer();
            var bronze = CreateFinished(24);
            var gold = CreateFinished(32, difficulty: Difficulty.Expert);
            var again = CreateFinished(32);
            career.AddRun(bronze);
            career.AddRun(gold);
            career.AddRun(again);

            Assert.That((bronze.Fans.Finish, bronze.Fans.Medals), Is.EqualTo((16, 4)));
            Assert.That((gold.Fans.Finish, gold.Fans.Medals), Is.EqualTo((0, 8 + 12)));
            Assert.That((again.Fans.Finish, again.Fans.Medals), Is.EqualTo((0, 0)));
        }

        [TestCase("garage-days", 40)]
        [TestCase("world-tour", 200)]
        public void AGoldMedalAtOncePaysAll(string tour, int fans)
        {
            var run = CreateFinished(200, tour);
            CreateCareer().AddRun(run);
            Assert.That(run.Fans.Finish + run.Fans.Medals, Is.EqualTo(fans));
        }

        [Test]
        public void MedalsAreKeptPerDifficulty()
        {
            var career = CreateCareer();
            career.AddRun(CreateFinished(24));
            career.AddRun(CreateFinished(32, difficulty: Difficulty.Expert));

            Assert.That(career.GetMedal("garage-days", Difficulty.Hard), Is.EqualTo("bronze"));
            Assert.That(career.GetMedal("garage-days", Difficulty.Expert), Is.EqualTo("gold"));
            Assert.That(career.GetMedal("garage-days", Difficulty.Easy), Is.Null);
            Assert.That(career.GetMedal("garage-days"), Is.EqualTo("gold"));
            Assert.That(career.GetBestRun("garage-days").TipsEarned, Is.EqualTo(32));
        }

        [Test]
        public void UpgradesCostAPointPerLevelAndCanBeSwapped()
        {
            var career = CreateCareer(240);
            var stamina = Config.Rules.Upgrades.First(upgrade => upgrade.Id == "stamina");
            var manager = Config.Rules.Upgrades.First(upgrade => upgrade.Id == "good-manager");

            Assert.That(career.ChangeLevel(manager, 1), Is.True);
            Assert.That(career.ChangeLevel(manager, 1), Is.False, "it has one level");
            Assert.That(career.ChangeLevel(stamina, 1), Is.True);
            Assert.That(career.ChangeLevel(stamina, 1), Is.False, "no points left");
            Assert.That(career.ChangeLevel(manager, -1), Is.True);
            Assert.That(career.ChangeLevel(manager, -1), Is.False);
            Assert.That(career.ChangeLevel(stamina, 1), Is.True);
            Assert.That(career.UpgradeEffects.Sum(effect => effect.Value), Is.EqualTo(20));
        }

        [Test]
        public void UpgradesAreHandedBackWhenThereAreTooFewPoints()
        {
            var profile = new TourProfile { Upgrades = { ["stamina"] = 2 }, Goals = { ["old"] = new List<int> { 80 } } };
            Assert.That(new TourCareer(Config, profile, Array.Empty<TourRun>()).PointsLeft, Is.EqualTo(1));

            profile.Upgrades["removed"] = 5;
            profile.Upgrades["stamina"] = 1;
            var career = new TourCareer(Config, profile, Array.Empty<TourRun>());
            Assert.That(career.PointsLeft, Is.EqualTo(0));
            Assert.That(profile.Upgrades["stamina"], Is.EqualTo(1));
        }

        [Test]
        public void EarnedGoalFansStayWhenTheFilesChange()
        {
            string saved = JsonConvert.SerializeObject(CreateCareer(500).Profile);
            var career = new TourCareer(Config, JsonConvert.DeserializeObject<TourProfile>(saved), Array.Empty<TourRun>());
            Assert.That(career.Fans, Is.EqualTo(500));
        }

        #region Goals

        /// <summary>The steps that were reached after runs where every song had this result.</summary>
        private static int GetSteps(string goal, Func<TourRun, TourSongStats> play, int runs = 1, string tour = "garage-days",
            Action<TourRun> change = null)
        {
            var career = CreateCareer();
            for (int i = 0; i < runs; i++)
            {
                var run = CreateRun(tour, i, new[] { "roadie" });
                PlayUntil(run, TourPhase.Ended, play);
                change?.Invoke(run);
                career.AddRun(run);
            }

            return career.GetReachedSteps(Config.Goals.First(other => other.Id == goal));
        }

        private static TourSongStats Stats(TourRun run, Action<TourSongStats> change)
        {
            var stats = CreateStats(run);
            change(stats);
            return stats;
        }

        [TestCase("gigs", 2, 0)]
        [TestCase("gigs", 3, 1)]
        [TestCase("gigs", 13, 2)]
        [TestCase("accurate-gigs", 1, 0)]
        [TestCase("accurate-gigs", 2, 1)]
        public void GoalsAddUpOverRuns(string goal, int runs, int steps) =>
            Assert.That(GetSteps(goal, null, runs), Is.EqualTo(steps));

        [Test]
        public void SongGoals()
        {
            Assert.That(GetSteps("activations", run => Stats(run, s => s.Activations = 7)), Is.EqualTo(1));
            Assert.That(GetSteps("activations-in-song", run => Stats(run, s => s.Activations = 3)), Is.EqualTo(0));
            Assert.That(GetSteps("activations-in-song", run => Stats(run, s => s.Activations = 4)), Is.EqualTo(1));
            Assert.That(GetSteps("long-star-power", run => Stats(run, s => s.StarPowerSeconds = 46)), Is.EqualTo(2));
            Assert.That(GetSteps("streak", run => Stats(run, s => s.BestStreak = 300)), Is.EqualTo(3));
            Assert.That(GetSteps("solos", run => Stats(run, s => s.Solos = new List<float> { 84, 85, 100 })), Is.EqualTo(1));
            Assert.That(GetSteps("five-stars", run => CreateStats(run, 5)), Is.EqualTo(1));
            Assert.That(GetSteps("notes", run => Stats(run, s => s.Notes = 1250)), Is.EqualTo(1));
            Assert.That(GetSteps("hammer-ons", run => Stats(run, s => s.HammerOns = 1250)), Is.EqualTo(2));
            Assert.That(GetSteps("accurate-hard-song", run => Stats(run, s => s.Percent = 96), tour: "monsters-of-metal"), Is.EqualTo(1));
            Assert.That(GetSteps("hard-song", null), Is.EqualTo(0));
            Assert.That(GetSteps("hard-song", null, tour: "monsters-of-metal"), Is.EqualTo(1));
            Assert.That(GetSteps("venues", null, 9), Is.EqualTo(0), "Garage Days only has 8");
            Assert.That(GetSteps("venues", null, 9, "world-tour"), Is.EqualTo(2));
        }

        [Test]
        public void ObjectiveGoals()
        {
            Assert.That(GetSteps("full-objectives", run => CreateStats(run, 3, 1), 2), Is.EqualTo(1));
            Assert.That(GetSteps("full-objectives", run => CreateStats(run, 3, 0.99f), 2), Is.EqualTo(0));
            Assert.That(GetSteps("different-objectives", run => CreateStats(run, 3, 1), tour: "world-tour"), Is.EqualTo(1));
            Assert.That(GetSteps("different-objectives", run => CreateStats(run, 3, 1), tour: "highway-61"), Is.EqualTo(0));
            Assert.That(GetSteps("full-stop", run => CreateStats(run, 3, 1)), Is.EqualTo(1));
            Assert.That(GetSteps("full-stop", run => CreateStats(run, 3, run.Gig == 0 ? 1 : 0)), Is.EqualTo(0));
        }

        [Test]
        public void RunGoals()
        {
            Assert.That(GetSteps("no-retries", null), Is.EqualTo(1));
            Assert.That(GetSteps("no-retries", null, change: run => run.RetriesUsed = 1), Is.EqualTo(0));
            Assert.That(GetSteps("no-shopping", null), Is.EqualTo(1));
            Assert.That(GetSteps("no-shopping", null, change: run => run.Shopped = true), Is.EqualTo(0));
            Assert.That(GetSteps("close-call", null), Is.EqualTo(0));
            Assert.That(GetSteps("close-call", run => Stats(run, s => s.LowestHealth = 9)), Is.EqualTo(1));
            Assert.That(GetSteps("four-star-run", null), Is.EqualTo(1));
            Assert.That(GetSteps("four-star-run", run => CreateStats(run, run.GigsDone == 2 ? 3 : 5)), Is.EqualTo(0));
            Assert.That(GetSteps("no-retries", null, change: run => run.Finished = false), Is.EqualTo(0));

            List<TourPerk> Hold(int count) => Config.Perks.Where(perk => perk.Group == TourPerk.STAR_POWER).Take(count).ToList();
            Assert.That(GetSteps("star-power-build", null, change: run => run.Perks = Hold(2)), Is.EqualTo(0));
            Assert.That(GetSteps("star-power-build", null, change: run => run.Perks = Hold(3)), Is.EqualTo(1));
        }

        [Test]
        public void BoldGoals()
        {
            var career = CreateCareer();
            for (int i = 0; i < 2; i++)
            {
                var run = CreateRun("garage-days", i, new[] { "roadie" });
                while (run.Phase != TourPhase.Ended)
                {
                    PlayUntil(run, run.Phase is TourPhase.Perks ? TourPhase.Shop : run.Phase);
                    if (run.Phase == TourPhase.Shop)
                    {
                        run.LeaveShop();
                    }

                    Play(run, kind: TourOfferKind.Bold);
                }

                career.AddRun(run);
            }

            Assert.That(career.GetReachedSteps(Config.Goals.First(goal => goal.Id == "bold-songs")), Is.EqualTo(1));
        }

        [Test]
        public void AGoalPaysEachStepOnce()
        {
            var career = CreateCareer();
            var run = CreateRun("garage-days");
            PlayUntil(run, TourPhase.Ended, run => Stats(run, s => s.BestStreak = 250));
            var first = career.AddRun(run);
            Assert.That(first.Goals.Where(goal => goal.Goal.Id == "streak").Select(goal => goal.Step.Fans), Is.EqualTo(new[] { 10, 20 }));

            run = CreateRun("garage-days");
            PlayUntil(run, TourPhase.Ended, run => Stats(run, s => s.BestStreak = 250));
            var second = career.AddRun(run);
            Assert.That(second.Goals.Select(goal => goal.Goal.Id), Has.No.Member("streak"));
            Assert.That(second.FansBefore, Is.EqualTo(first.FansAfter));
        }

        #endregion
    }
}
