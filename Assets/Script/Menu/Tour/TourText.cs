using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core;
using YARG.Localization;
using YARG.Tour;

namespace YARG.Menu.Tour
{
    /// <summary>The longer texts of the Tour pages.</summary>
    public static class TourText
    {
        private const string ROOT = "Menu.Tour.";
        private const string SEPARATOR = "  ·  ";
        private const string GOLD = "<color=#FFD43A>";

        public static readonly Difficulty[] Difficulties = { Difficulty.Easy, Difficulty.Medium, Difficulty.Hard, Difficulty.Expert };

        public static string Get(string key) => Localize.Key(ROOT + key);
        public static string Get<T>(string key, T value) => Localize.KeyFormat(ROOT + key, value);
        public static string Get<T1, T2>(string key, T1 first, T2 second) => Localize.KeyFormat(ROOT + key, first, second);
        public static string Get<T1, T2, T3>(string key, T1 first, T2 second, T3 third) =>
            Localize.KeyFormat(ROOT + key, first, second, third);

        /// <summary>"1 song", "4 songs"</summary>
        public static string Count(string key, int count) => count == 1 ? Get($"Count.{key}.One") : Get($"Count.{key}.Many", count);

        public static string Join(params string[] parts) => string.Join(SEPARATOR, parts.Where(part => !string.IsNullOrEmpty(part)));

        private static string Lines(params string[] lines) => string.Join("\n", lines.Where(line => line != null));

        private static string Gold(string text) => $"{GOLD}{text}</color>";

        /// <summary>"Rehearsal Room"; empty if no venue is installed.</summary>
        private static string GetVenue(TourStopPlan plan) => plan.Venue == null ? "" : TourVenues.GetDisplayName(plan.Venue);

        #region Tours

        public static string GetSize(TourDefinition tour) => Join(Count("Songs", tour.GigCount), Count("Stops", tour.Stops.Count));

        /// <summary>What a tour is about, what its medals need and how the player did.</summary>
        /// <param name="difficulty">Only looks at this one if set.</param>
        public static string DescribeTour(TourDefinition tour, TourCareer career, Difficulty? difficulty)
        {
            var rules = career.Config.Rules;
            var ratings = tour.Stops.SelectMany(stop => stop.Gigs).ToList();
            // A fixed setlist has no easier or harder choice
            int lowest = Math.Max(0, ratings.Min() + (tour.FixedSongs ? 0 : rules.Songs.Safe.Rating));
            int highest = Math.Min(6, ratings.Max() + (tour.FixedSongs ? 0 : rules.Songs.Bold.Rating));

            string best;
            if (!career.IsOpen(tour))
            {
                best = Gold(GetLock(tour, career));
            }
            else if (difficulty is { } chosen)
            {
                best = Lines(
                    Get("Tours.Damage", $"{tour.Damage * rules.DifficultyDamage[chosen]:0.#}"),
                    GetResult(tour, career, chosen) is { } result ? Gold(Get("Tours.Best", result)) : null);
            }
            else
            {
                var results = Difficulties.Select(each => (each, Result: GetResult(tour, career, each))).Where(each => each.Result != null)
                    .Select(each => $"{each.each.ToLocalizedName()}: {Gold(each.Result)}").ToArray();
                best = results.Length == 0 ? Get("Tours.NotPlayed") : Lines(results);
            }

            return Lines(
                tour.Text, "",
                GetSize(tour),
                Get("Tours.Ratings", lowest, highest),
                string.Join(", ", tour.Stops.Select(stop => stop.Name)), "",
                Join(rules.Medals.Select((medal, i) => $"{medal.Name}: {Count("Tips", tour.GetMedalTips(rules, i))}").ToArray()), "",
                best);
        }

        /// <summary>What opens a tour that is still closed.</summary>
        private static string GetLock(TourDefinition tour, TourCareer career)
        {
            var unfinished = career.GetToursToFinish(tour).Select(other => other.Name).ToList();
            return Lines(
                unfinished.Count == 0 ? null
                    : Get("Tours.NeedsTour", unfinished.Aggregate((first, second) => Get("Tours.And", first, second))),
                career.Rank >= tour.Rank ? null
                    : Get("Tours.NeedsRank", tour.Rank, career.Config.Rules.Ranks[tour.Rank - 1] - career.Fans));
        }

        /// <summary>The medal of the best run, or how far it got; null without a run.</summary>
        public static string GetResult(TourDefinition tour, TourCareer career, Difficulty? difficulty)
        {
            string medal = career.GetMedal(tour.Id, difficulty);
            if (medal != null)
            {
                return career.Config.Rules.Medals.First(other => other.Id == medal).Name;
            }

            var best = career.GetBestRun(tour.Id, difficulty);
            return best == null ? null
                : best.Finished ? Get("Tours.Finished")
                : Get("Progress", best.GigsDone, Count("Songs", best.Tour.GigCount));
        }

        /// <summary>Where a run is: the stop and the song.</summary>
        public static string GetPlace(TourRun run) => Join(
            Get("Run.Stop", run.Stop + 1, run.Tour.Stops.Count),
            run.CurrentStop.Name,
            Get("Run.Song", Math.Min(run.GigsDone + 1, run.Tour.GigCount), run.Tour.GigCount));

        public static string GetHeader(TourRun run) => Join(run.Tour.Name, run.Difficulty.ToLocalizedName());

        #endregion

        #region Stops

        /// <summary>Whether a set list decides the songs and venue of a stop, and none is chosen yet.</summary>
        private static bool HasOpenSet(TourRun run, int stop) => run.Tour.Stops[stop].Sets.Count > 0 && run.Plans[stop].Set == null;

        /// <summary>"4 songs", or "6 set lists" when one of those has to be chosen first.</summary>
        public static string GetStopSize(TourRun run, int stop) => HasOpenSet(run, stop)
            ? Count("Sets", run.Tour.Stops[stop].Sets.Count)
            : Count("Songs", run.Tour.Stops[stop].Gigs.Count);

        /// <summary>Venue, objective and twist on one line.</summary>
        public static string GetStopLine(TourRun run, int stop) => Join(
            HasOpenSet(run, stop) ? null : GetVenue(run.Plans[stop]),
            GetObjective(run, stop).Name,
            run.GetTwist(stop) is { } twist ? Gold(twist.Name) : null);

        public static string DescribeStop(TourRun run, int stop)
        {
            var twist = run.GetTwist(stop);
            string venue = HasOpenSet(run, stop) ? "" : GetVenue(run.Plans[stop]);
            var ratings = run.Tour.Stops[stop].Gigs.Distinct().ToList();
            var played = run.Gigs.Where(gig => gig.Stop == stop).ToList();

            return Lines(
                venue.Length > 0 ? Get("Stop.Venue", venue) : null,
                Join(GetStopSize(run, stop), ratings.Count == 1
                    ? Get("Stop.Rating", ratings[0]) : Get("Tours.Ratings", ratings.Min(), ratings.Max())), "",
                Gold(Get("Stop.Objective", GetObjective(run, stop).Name)),
                GetObjective(run, stop).Text,
                GetTargets(run, stop),
                twist == null ? null : $"\n{Gold(Get("Stop.Twist", twist.Name))}\n{twist.Text}",
                twist == null || twist.Tips == 0 ? null : Get("Stop.TwistTips", Count("Tips", twist.Tips)),
                played.Count == 0 ? null : "",
                played.Count == 0 ? null : string.Join("\n", played.Select(gig =>
                    Join(gig.Title, Count("Stars", Math.Min(gig.Stats.Stars, 5)), Count("Tips", gig.Tips)))));
        }

        /// <summary>The songs of a set list.</summary>
        public static string DescribeSet(TourSet set) => string.Join("\n", set.Songs.Select(song => song switch
        {
            TourSet.CHOICE => Get("Sets.Choice"),
            TourSet.RANDOM => Get("Sets.Random"),
            _              => song,
        }));

        public static TourObjective GetObjective(TourRun run, int stop) =>
            run.Objectives.First(objective => objective.Id == run.Plans[stop].Objective);

        /// <summary>What an objective asks for with the perks the player has.</summary>
        public static string GetTargets(TourRun run, int stop)
        {
            var objective = GetObjective(run, stop);
            float multiplier = objective.GetTargetMultiplier(
                run.GetEffects(stop).Multiplier(TourEffectType.ObjectiveTargets));
            return Get(objective.Measure == TourMeasure.Overstrums ? "Stop.TargetsStrums" : "Stop.Targets",
                $"{objective.ZeroAt * multiplier:0.#}", $"{objective.FullAt * multiplier:0.#}", run.Rules.Tips.Objective);
        }

        #endregion

        /// <summary>"-2", "+4"</summary>
        public static string Signed(int value) => value > 0 ? $"+{value}" : value.ToString();

        /// <summary>The text of a goal for one of its steps.</summary>
        public static string GetGoal(TourGoal goal, int target) => goal.Text.Replace("{0}", target.ToString("N0"));

        public static string DescribeGoal(TourGoal goal, TourCareer career)
        {
            int reached = career.GetReachedSteps(goal);
            var lines = new List<string>();
            for (int i = 0; i < goal.Steps.Count; i++)
            {
                var step = goal.Steps[i];
                string line = Join(GetGoal(goal, step.Target), Count("Fans", step.Fans));
                lines.Add(i < reached ? Gold(Join(line, Get("Goals.Done"))) : line);
            }

            lines.Add("");
            lines.Add(Get("Goals.SoFar", Math.Floor(career.GetProgress(goal)).ToString("N0")));
            return string.Join("\n", lines);
        }
    }
}
