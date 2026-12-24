using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Localization;

namespace YARG.Tour
{
    /// <summary>What the player reads about a tour during a song and on the score screen.</summary>
    public static class TourSongText
    {
        private const string KEY = "Gameplay.Tour.";

        /// <summary>Rounded up, so that only empty health shows as 0.</summary>
        public static int GetHealth(float health) => (int) Math.Ceiling(health);

        /// <summary>The objective with the tips it pays so far, and below that how it is going.</summary>
        /// <param name="time">The time in the song.</param>
        /// <param name="speed">The song speed, which countdowns have to follow.</param>
        public static string GetObjectiveStatus(TourRun run, TourObjectiveTracker tracker, double time, float speed)
        {
            float multiplier = run.Effects.Multiplier(TourEffectType.ObjectiveTips);
            string status = Localize.KeyFormat(KEY + "Objective", tracker.Objective.Name,
                Math.Round(run.GetObjectiveTips(tracker.Share) * multiplier),
                Math.Round(run.Rules.Tips.Objective * multiplier));

            string progress = GetProgress(tracker);
            if (tracker.Objective.Measure is TourMeasure.BusiestNotes or TourMeasure.LastNotes && tracker.Parts.Count > 0)
            {
                var part = tracker.Parts[0];
                if (time < part.Start)
                {
                    progress = Localize.KeyFormat(KEY + "StartsIn", GetTime((part.Start - time) / speed));
                }
                else if (time < part.End)
                {
                    progress = Localize.KeyFormat(KEY + "TimeLeft", progress, GetTime((part.End - time) / speed));
                }
            }

            return $"{status}\n{progress}";
        }

        private static string GetProgress(TourObjectiveTracker tracker)
        {
            string kind = tracker.Objective.Measure switch
            {
                TourMeasure.Activations or TourMeasure.FullActivations or TourMeasure.MultiplierActivations => "Activations",
                TourMeasure.StarPowerTime                           => "Seconds",
                TourMeasure.Sections or TourMeasure.MarkedSections  => "Sections",
                TourMeasure.Comebacks when tracker.Total == 0       => "NoBreaks",
                TourMeasure.Comebacks                               => "Comebacks",
                TourMeasure.LongNotes                               => "LongNotes",
                TourMeasure.StreakNotes                             => "StreakNotes",
                TourMeasure.StarPowerNotes                          => "StarPowerNotes",
                TourMeasure.Overstrums                              => "Overstrums",
                _                                                   => "Notes",
            };

            // Long notes only mean something as a share, as nobody knows how many seconds of them a song has
            double done = tracker.Objective.Measure == TourMeasure.LongNotes ? tracker.Result : tracker.Done;
            return Localize.KeyFormat(KEY + "Progress." + kind, Math.Floor(done), Math.Round(tracker.Total),
                tracker.Objective.Notes, tracker.Objective.Accuracy);
        }

        private static string GetTime(double seconds) =>
            TimeSpan.FromSeconds(Math.Ceiling(seconds)).ToString(@"m\:ss");

        /// <summary>
        /// The tips a song paid, and what it did to the health, as names and amounts for two columns. What didn't matter is
        /// left out.
        /// </summary>
        public static List<(string Name, string Amount)> GetResult(TourRun run, TourGigResult result)
        {
            const string RESULT = "Menu.ScoreScreen.Tour.";
            var tips = new List<(string Name, int Tips)>
            {
                (Localize.Key(RESULT + "Stars"), result.StarTips),
                (run.Objectives.First(objective => objective.Id == result.Objective).Name, result.ObjectiveTips),
            };

            void AddExtra(string name, int amount)
            {
                if (amount != 0)
                {
                    tips.Add((name, amount));
                }
            }

            AddExtra(Localize.Key(RESULT + result.Offer), result.OfferTips);
            AddExtra(Localize.Key(RESULT + "Perks"), result.PerkTips);
            AddExtra(run.GetTwist(result.Stop)?.Name, result.TwistTips);

            var lines = tips.Select(line => (line.Name, line.Tips.ToString("+0;-0;0"))).ToList();
            lines.Add((Localize.Key(RESULT + "Total"), result.Tips.ToString()));
            lines.Add(("", ""));
            lines.Add((Localize.Key(RESULT + "HealthBefore"), GetHealth(result.HealthBefore).ToString()));
            lines.Add((Localize.Key(RESULT + "HealthAfter"), GetHealth(result.HealthAfter).ToString()));
            return lines;
        }
    }
}
