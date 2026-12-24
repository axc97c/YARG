using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using YARG.Achievements;
using YARG.Localization;

namespace YARG.Menu.Achievements
{
    /// <summary>The wording of everything that shows achievements.</summary>
    public static class AchievementText
    {
        private const string KEY = "Menu.Achievements.";
        private const string SEPARATOR = "  ·  ";
        private const int MAX_ERRORS = 3;

        private static readonly HashSet<string> PercentStats = new()
        {
            "accuracy", "speed", "progress", "meter", "starPowerLeft", "worstSolo", "upStrums", "kicks", "topPhrases",
        };

        /// <summary>How many have been got, such as "9 of 18".</summary>
        public static string GetCount(IReadOnlyCollection<AchievementStatus> statuses) =>
            Localize.KeyFormat(KEY + "Count", statuses.Count(status => status.IsUnlocked), statuses.Count);

        public static string GetName(AchievementStatus status) =>
            status.IsHidden ? Localize.Key(KEY + "Secret") : status.Achievement.Name;

        /// <summary>What to do for the next step, or for the last one when all are done.</summary>
        public static string GetText(AchievementStatus status)
        {
            var steps = status.Achievement.Steps;
            return status.IsHidden ? status.Achievement.Hint : steps[Math.Min(status.StepsDone, steps.Count - 1)].Text;
        }

        /// <summary>Progress in the next step. Empty for a secret, as it would give something away.</summary>
        public static string GetState(AchievementStatus status) =>
            status.IsHidden ? string.Empty
            : status.IsFinished ? Localize.Key(KEY + "Completed")
            : GetProgress(status.Achievement.Steps[status.StepsDone].Rule, status.Next);

        /// <summary>Such as "23 of 50 songs".</summary>
        public static string GetProgress(AchievementRule rule, RuleProgress progress) => progress.Target == 1
            ? Localize.Key(KEY + "NotDone")
            : Localize.KeyFormat(KEY + "Progress." + GetUnit(rule), Format(rule, progress.Value), Format(rule, progress.Target));

        /// <summary>How much progress went up, such as "+4". Empty when too little to change the numbers shown.</summary>
        public static string GetChange(AchievementRule rule, RuleProgress before, RuleProgress now)
        {
            double change = Round(rule, now.Value) - Round(rule, before.Value);
            return change <= 0 ? string.Empty : "+" + Format(rule, change) + (IsPercentage(rule) ? "%" : string.Empty);
        }

        /// <summary>Such as "Step 2 of 3". Empty when there is only one.</summary>
        /// <param name="step">Counted from 0.</param>
        public static string GetStep(AchievementStatus status, int step)
        {
            int count = status.Achievement.Steps.Count;
            return count == 1 ? string.Empty : Localize.KeyFormat(KEY + "Step", step + 1, count);
        }

        /// <summary>When a step was unlocked, by whom and with what. Null when only a later step was saved.</summary>
        public static string GetUnlock(AchievementUnlock unlock)
        {
            if (unlock == null)
            {
                return string.Empty;
            }

            string song = string.IsNullOrEmpty(unlock.Artist)
                ? unlock.Song
                : Localize.KeyFormat(KEY + "SongByArtist", unlock.Song, unlock.Artist);
            return string.Join(SEPARATOR, new[]
            {
                unlock.Date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture), unlock.Players, song,
            }.Where(part => !string.IsNullOrEmpty(part)));
        }

        /// <summary>Which career, artist or song the progress is about. Empty when that says nothing.</summary>
        public static string GetSubject(AchievementRule rule, RuleProgress progress) =>
            progress.Subject == null || IsArbitrary(rule, progress) || rule.Careers?.Count == 1
                ? string.Empty
                : Localize.KeyFormat(KEY + (rule.Within == AchievementWithin.Week ? "SubjectWeek" : "Subject"), progress.Subject);

        /// <summary>The heading above <see cref="RuleProgress.Missing"/>. Empty when it shouldn't be shown.</summary>
        public static string GetMissingHeading(AchievementRule rule, RuleProgress progress)
        {
            if (progress.Missing == null || progress.Missing.Count == 0 || IsArbitrary(rule, progress))
            {
                return string.Empty;
            }

            int needed = (int) Math.Ceiling(progress.Target - progress.Value);
            return needed < progress.Missing.Count
                ? Localize.KeyFormat(KEY + "MissingAny", needed, progress.Missing.Count)
                : Localize.KeyFormat(KEY + "Missing", progress.Missing.Count);
        }

        /// <summary>The first few mistakes in the file.</summary>
        public static string GetErrors(IReadOnlyList<string> errors)
        {
            // The line saying how many more there are would take as much room as the last one
            int shown = errors.Count > MAX_ERRORS ? MAX_ERRORS - 1 : errors.Count;
            var lines = errors.Take(shown).ToList();
            if (shown < errors.Count)
            {
                lines.Add(Localize.KeyFormat(KEY + "MoreErrors", errors.Count - shown));
            }

            return string.Join("\n", lines);
        }

        /// <summary>Without any songs played, the closest career or tier is just the first in the list.</summary>
        private static bool IsArbitrary(AchievementRule rule, RuleProgress progress) =>
            progress.Value == 0 && rule.HasOwnTarget && rule.Careers?.Count != 1;

        private static bool IsPercentage(AchievementRule rule) => rule.Stat != null && PercentStats.Contains(rule.Stat);

        /// <summary>The name of the text for what a rule counts.</summary>
        private static string GetUnit(AchievementRule rule)
        {
            if (IsPercentage(rule))
            {
                return "Percent";
            }

            return rule.Count switch
            {
                AchievementCount.CareerSongs or AchievementCount.TierSongs => "Songs",
                AchievementCount.Plays or AchievementCount.Events or AchievementCount.TourBreakdowns => "Times",
                AchievementCount.CareerTypes or AchievementCount.ChallengeTypes or AchievementCount.ChallengeKinds => "Types",
                AchievementCount.TourRank => "Other",
                AchievementCount.Total or AchievementCount.Best => rule.Stat switch
                {
                    "score" => "Points",
                    "streak" or "bandStreak" or "perfectSolo" => "Notes",
                    "minutes" or "setlistMinutes" => "Minutes",
                    "starPowerSeconds" => "Seconds",
                    "stars" or "bandStars" => "Stars",
                    "players" or "bandStarPower" => "Players",
                    "hammerOns" or "hammerOnsStrummed" => "HammerOns",
                    "starPowerUses" or "fillUses" or "perfectPercussion" or "revives" or "unisons" => "Times",
                    _ => "Other",
                },
                _ => rule.Count.ToString(),
            };
        }

        /// <summary>Rounds down, so that nothing looks reached before it is.</summary>
        private static double Round(AchievementRule rule, double value)
        {
            // Values like 95% come from fractions, which aren't exact
            const double TOLERANCE = 0.0001;
            return IsPercentage(rule) ? Math.Floor(value * 10 + TOLERANCE) / 10 : Math.Floor(value + TOLERANCE);
        }

        private static string Format(AchievementRule rule, double value) =>
            Round(rule, value).ToString("#,0.#", CultureInfo.InvariantCulture);
    }
}
