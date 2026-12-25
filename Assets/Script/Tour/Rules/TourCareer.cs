using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using YARG.Core;

namespace YARG.Tour
{
    /// <summary>The fans one run gave.</summary>
    public class TourFans
    {
        public int Tips;
        /// <summary>For finishing the tour for the first time.</summary>
        public int Finish;
        /// <summary>For medals the player didn't have on this tour yet.</summary>
        public int Medals;

        [JsonIgnore]
        public int Total => Tips + Finish + Medals;
    }

    /// <summary>What a player keeps between runs, apart from the runs themselves. Saved as JSON.</summary>
    public class TourProfile
    {
        /// <summary>By goal id: the fans each reached step gave. Kept as they were, whatever the files say later.</summary>
        public Dictionary<string, List<int>> Goals = new();
        /// <summary>By upgrade id.</summary>
        public Dictionary<string, int> Upgrades = new();
    }

    /// <summary>A goal step that was just reached.</summary>
    public class TourGoalReached
    {
        public TourGoal     Goal;
        public TourGoalStep Step;
    }

    /// <summary>What the end of a run brought.</summary>
    public class TourRunRewards
    {
        public List<TourGoalReached> Goals = new();
        public int FansBefore;
        public int FansAfter;
        public int RankBefore;
        public int RankAfter;
        public List<TourDefinition> OpenedTours = new();
    }

    /// <summary>Works out a player's fans, rank, open tours, medals, upgrades and goals from everything played.</summary>
    public class TourCareer
    {
        public readonly TourConfig  Config;
        public readonly TourProfile Profile;
        /// <summary>The runs that have ended, newest first.</summary>
        public readonly List<TourRun> Runs;

        public TourCareer(TourConfig config, TourProfile profile, IEnumerable<TourRun> endedRuns)
        {
            Config = config;
            Profile = profile;
            Runs = endedRuns.ToList();
            if (Config.Rules == null)
            {
                return;
            }

            // The files may have changed since the upgrades were chosen
            foreach (string id in Profile.Upgrades.Keys.ToList())
            {
                int levels = Config.Rules.Upgrades.FirstOrDefault(upgrade => upgrade.Id == id)?.Levels ?? 0;
                Profile.Upgrades[id] = Math.Min(Profile.Upgrades[id], levels);
            }

            if (PointsLeft < 0)
            {
                Profile.Upgrades.Clear();
            }
        }

        public int Fans => Runs.Sum(run => run.Fans.Total) + Profile.Goals.Values.Sum(steps => steps.Sum());

        public int Rank => GetRank(Fans);

        /// <summary>The fans in total that the next rank needs; null at the highest rank.</summary>
        public int? NextRankFans => Rank < Config.Rules.Ranks.Count ? Config.Rules.Ranks[Rank] : null;

        // Without rules a run can still end
        private int GetRank(int fans) => Config.Rules?.Ranks.Count(needed => fans >= needed) ?? 0;

        #region Tours

        /// <summary>A tour that was finished once stays open, whatever the files say later.</summary>
        public bool IsOpen(TourDefinition tour) =>
            HasFinished(tour.Id) || (Rank >= tour.Rank && !GetToursToFinish(tour).Any());

        /// <summary>The tours that still have to be finished to open this one.</summary>
        public IEnumerable<TourDefinition> GetToursToFinish(TourDefinition tour) =>
            Config.Tours.Where(other => tour.After.Contains(other.Id) && !HasFinished(other.Id));

        public bool HasFinished(string tour) => Runs.Any(run => run.Finished && run.Tour.Id == tour);

        /// <summary>The id of the best medal; null without one.</summary>
        /// <param name="difficulty">Medals are kept per difficulty. Null looks at all of them.</param>
        public string GetMedal(string tour, Difficulty? difficulty = null)
        {
            int best = GetBestMedal(Runs.Where(run => run.Tour.Id == tour && (difficulty == null || run.Difficulty == difficulty)));
            return best == -1 ? null : Config.Rules.Medals[best].Id;
        }

        private int GetBestMedal(IEnumerable<TourRun> runs) => runs
            .Select(run => Config.Rules.Medals.FindIndex(medal => medal.Id == run.Medal)).DefaultIfEmpty(-1).Max();

        /// <summary>The run that got furthest, and of those the one with the most tips; null without any.</summary>
        public TourRun GetBestRun(string tour, Difficulty? difficulty = null) => Runs
            .Where(run => run.Tour.Id == tour && (difficulty == null || run.Difficulty == difficulty))
            .OrderByDescending(run => run.Finished).ThenByDescending(run => run.GigsDone)
            .ThenByDescending(run => run.TipsEarned).FirstOrDefault();

        #endregion

        #region Upgrades

        /// <summary>Every rank gives a point.</summary>
        public int Points => Rank;

        public int PointsLeft => Points - Profile.Upgrades.Values.Sum();

        public int GetLevel(TourUpgrade upgrade) => Profile.Upgrades.TryGetValue(upgrade.Id, out int level) ? level : 0;

        /// <returns>Whether it was possible.</returns>
        public bool ChangeLevel(TourUpgrade upgrade, int change)
        {
            int level = GetLevel(upgrade) + change;
            if (level < 0 || level > upgrade.Levels || change > PointsLeft)
            {
                return false;
            }

            Profile.Upgrades[upgrade.Id] = level;
            return true;
        }

        public IEnumerable<TourEffect> UpgradeEffects => Config.Rules.Upgrades
            .SelectMany(upgrade => Enumerable.Repeat(upgrade.Effects, GetLevel(upgrade))).SelectMany(effects => effects);

        #endregion

        /// <summary>
        /// Adds a run that just ended: works out its fans and the goals it reached. Save the run and
        /// <see cref="Profile"/> afterwards.
        /// </summary>
        public TourRunRewards AddRun(TourRun run)
        {
            var opened = Config.Tours.Where(IsOpen).ToList();
            var rewards = new TourRunRewards { FansBefore = Fans, RankBefore = Rank };

            var rules = run.Rules;
            run.Fans.Tips = run.TipsEarned * rules.Fans.PerTip;
            if (run.Finished && !HasFinished(run.Tour.Id))
            {
                run.Fans.Finish = run.Tour.GigCount * rules.Fans.FinishPerGig;
            }

            var earned = Runs.Where(other => other.Tour.Id == run.Tour.Id).Select(other => other.Medal).ToList();
            int bestBefore = rules.Medals.FindLastIndex(medal => earned.Contains(medal.Id));
            int bestNow = rules.Medals.FindIndex(medal => medal.Id == run.Medal);
            run.Fans.Medals = rules.Medals.Where((_, i) => i > bestBefore && i <= bestNow)
                .Sum(medal => medal.FansPerGig * run.Tour.GigCount);

            Runs.Insert(0, run);

            foreach (var goal in Config.Goals)
            {
                if (!Profile.Goals.TryGetValue(goal.Id, out var reached))
                {
                    reached = new List<int>();
                }

                double progress = GetProgress(goal);
                foreach (var step in goal.Steps.Skip(reached.Count).TakeWhile(step => progress >= step.Target))
                {
                    reached.Add(step.Fans);
                    Profile.Goals[goal.Id] = reached;
                    rewards.Goals.Add(new TourGoalReached { Goal = goal, Step = step });
                }
            }

            rewards.FansAfter = Fans;
            rewards.RankAfter = Rank;
            rewards.OpenedTours = Config.Tours.Where(IsOpen).Except(opened).ToList();
            return rewards;
        }

        #region Goals

        public int GetReachedSteps(TourGoal goal) => Profile.Goals.TryGetValue(goal.Id, out var steps) ? steps.Count : 0;

        /// <summary>How far a goal is, to compare with the targets of its steps.</summary>
        public double GetProgress(TourGoal goal)
        {
            var gigs = Runs.SelectMany(run => run.Gigs).Where(gig => Counts(goal, gig)).ToList();
            double Best(Func<TourGigResult, double> value) => gigs.Select(value).DefaultIfEmpty(0).Max();

            return goal.Measure switch
            {
                TourGoalMeasure.Gigs              => gigs.Count,
                TourGoalMeasure.Venues            => gigs.Select(gig => gig.Venue).Where(venue => venue != null).Distinct().Count(),
                TourGoalMeasure.Notes             => gigs.Sum(gig => (double) gig.Stats.Notes),
                TourGoalMeasure.HammerOns         => gigs.Sum(gig => (double) gig.Stats.HammerOns),
                TourGoalMeasure.Activations       => gigs.Sum(gig => gig.Stats.Activations),
                TourGoalMeasure.ActivationsInSong => Best(gig => gig.Stats.Activations),
                TourGoalMeasure.StarPowerSeconds  => Best(gig => gig.Stats.StarPowerSeconds),
                TourGoalMeasure.Streak            => Best(gig => gig.Stats.BestStreak),
                TourGoalMeasure.Solos             => Runs.SelectMany(run => run.Gigs)
                    .Sum(gig => gig.Stats.Solos.Count(percent => percent >= goal.Accuracy)),
                TourGoalMeasure.FullObjectives    => gigs.Where(gig => gig.FullObjective).Select(gig => gig.Objective).Distinct().Count(),
                TourGoalMeasure.FullStops         => Runs.Sum(run => run.Gigs.GroupBy(gig => gig.Stop).Count(stop =>
                    stop.All(gig => gig.FullObjective) && stop.Count() == run.Tour.Stops[stop.Key].Gigs.Count)),
                TourGoalMeasure.Runs              => Runs.Count(run => Counts(goal, run)),
                _                                 => throw new ArgumentOutOfRangeException(nameof(goal)),
            };
        }

        private static bool Counts(TourGoal goal, TourGigResult gig) =>
            gig.Stats.Stars >= (goal.Stars ?? 0) &&
            gig.Stats.Percent >= (goal.Accuracy ?? 0) &&
            gig.Rating >= (goal.Rating ?? 0) &&
            (!goal.Bold || gig.Offer == TourOfferKind.Bold) &&
            (!goal.FullObjective || gig.FullObjective);

        private static bool Counts(TourGoal goal, TourRun run) =>
            run.Finished &&
            (goal.Tour == null || run.Tour.Id == goal.Tour) &&
            (!goal.NoRetries || run.RetriesUsed == 0) &&
            (!goal.NoPurchases || !run.Shopped) &&
            (goal.HealthBelow == null || run.LowestHealth < goal.HealthBelow) &&
            (goal.StarsEveryGig == null || run.Gigs.All(gig => gig.Stats.Stars >= goal.StarsEveryGig)) &&
            (goal.StarPowerPerks == null || run.Perks.Count(perk => perk.Group == TourPerk.STAR_POWER) >= goal.StarPowerPerks);

        #endregion
    }
}
