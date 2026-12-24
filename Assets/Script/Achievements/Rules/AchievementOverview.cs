using System;
using System.Collections.Generic;
using System.Linq;

namespace YARG.Achievements
{
    /// <summary>
    /// A step someone reached: who, when and with what. Saved in the score database, so it stays unlocked whatever
    /// happens to the config file or the songs.
    /// </summary>
    public class AchievementUnlock
    {
        public int      Id            { get; set; }
        public string   AchievementId { get; set; }
        /// <summary>Counted from 0.</summary>
        public int      Step          { get; set; }
        public DateTime Date          { get; set; }
        /// <summary>Everyone who did it at that moment, separated by commas; empty if nobody had joined.</summary>
        public string   Players       { get; set; }
        /// <summary>The song or challenge; null for anything else.</summary>
        public string   Song          { get; set; }
        public string   Artist        { get; set; }
        /// <summary>The players have been told about it.</summary>
        public bool     Shown         { get; set; }
    }

    /// <summary>One achievement as the pages show it.</summary>
    public class AchievementStatus
    {
        public Achievement Achievement { get; }
        /// <summary>One for each step.</summary>
        public IReadOnlyList<RuleProgress> Progress { get; }
        /// <summary>One for each step; null where it isn't unlocked.</summary>
        public IReadOnlyList<AchievementUnlock> Unlocks { get; }

        /// <summary>Unlocking a step unlocks the ones before it too.</summary>
        public int StepsDone { get; }

        /// <summary>Counts as got from its first step on.</summary>
        public bool IsUnlocked => StepsDone > 0;
        public bool IsFinished => StepsDone == Achievement.Steps.Count;

        /// <summary>A secret that only shows its hint.</summary>
        public bool IsHidden => Achievement.Group.Secret && !IsUnlocked;

        /// <summary>Progress in the first step that isn't unlocked; null when all are.</summary>
        public RuleProgress Next => IsFinished ? null : Progress[StepsDone];

        public AchievementStatus(Achievement achievement, IReadOnlyList<RuleProgress> progress,
            IReadOnlyList<AchievementUnlock> unlocks)
        {
            Achievement = achievement;
            Progress = progress;
            Unlocks = unlocks;
            StepsDone = unlocks.Count;
            while (StepsDone > 0 && unlocks[StepsDone - 1] == null)
            {
                StepsDone--;
            }
        }
    }

    /// <summary>Where everything stands at one moment.</summary>
    public class AchievementOverview
    {
        /// <summary>The achievements in the list, in the order of the config file. Leaves out hidden instruments.</summary>
        public IReadOnlyList<AchievementStatus> Statuses { get; private set; }
        /// <summary>Reached, but not among the saved unlocks yet.</summary>
        public IReadOnlyList<AchievementUnlock> NewUnlocks { get; private set; }

        public static AchievementOverview Create(AchievementConfig config, AchievementHistory history,
            IEnumerable<AchievementUnlock> saved)
        {
            var evaluator = new AchievementEvaluator(history);
            var savedById = saved.ToLookup(unlock => unlock.AchievementId);
            var statuses = new List<AchievementStatus>();
            var newUnlocks = new List<AchievementUnlock>();
            foreach (var achievement in config.Achievements.Where(evaluator.IsShown))
            {
                var progress = achievement.Steps.Select(step => evaluator.GetProgress(step.Rule)).ToList();
                var unlocks = new AchievementUnlock[progress.Count];
                for (int i = 0; i < unlocks.Length; i++)
                {
                    unlocks[i] = savedById[achievement.Id].FirstOrDefault(unlock => unlock.Step == i);
                    if (unlocks[i] == null && progress[i].IsReached)
                    {
                        unlocks[i] = AchievementEvaluator.FindUnlock(history, achievement.Steps[i].Rule);
                        unlocks[i].AchievementId = achievement.Id;
                        unlocks[i].Step = i;
                        newUnlocks.Add(unlocks[i]);
                    }
                }

                statuses.Add(new AchievementStatus(achievement, progress, unlocks));
            }

            return new AchievementOverview
            {
                Statuses = statuses,
                NewUnlocks = newUnlocks.OrderBy(unlock => unlock.Date).ToList(),
            };
        }

        /// <summary>The ones closest to their next step, closest first. Secrets stay secret.</summary>
        public IEnumerable<AchievementStatus> GetNearlyThere(int count) => Statuses
            .Where(status => !status.IsHidden && status.Next is { Fraction: > 0 })
            .OrderByDescending(status => status.Next.Fraction)
            .Take(count);

        /// <summary>
        /// The ones that came closer to their next step since <paramref name="before"/> without reaching it, closest first.
        /// </summary>
        public IEnumerable<AchievementStatus> GetMoved(AchievementOverview before)
        {
            var old = before.Statuses.ToDictionary(status => status.Achievement.Id);
            return Statuses.Where(status => !status.IsHidden && status.Next is { Fraction: > 0 } next &&
                    old.TryGetValue(status.Achievement.Id, out var last) && last.StepsDone == status.StepsDone &&
                    last.Next is { } lastNext && next.Fraction > lastNext.Fraction)
                .OrderByDescending(status => status.Next.Fraction);
        }
    }
}
