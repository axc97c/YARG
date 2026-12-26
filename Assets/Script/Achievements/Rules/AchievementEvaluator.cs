using System;
using System.Collections.Generic;
using System.Linq;

namespace YARG.Achievements
{
    /// <summary>How far a rule is.</summary>
    public class RuleProgress
    {
        public double Value;
        public double Target;
        /// <summary>What <see cref="Value"/> is about when only the best one counts, such as a career or an artist.</summary>
        public string Subject;
        /// <summary>For something with a fixed list, such as four bands: what is done and what is left. Otherwise null.</summary>
        public IReadOnlyList<string> Done;
        public IReadOnlyList<string> Missing;

        // Values like 95% come from fractions, which aren't exact
        public bool IsReached => Target > 0 && Value >= Target - 0.0001;

        /// <summary>0-1.</summary>
        public double Fraction => Target > 0 ? Math.Min(Value / Target, 1) : 0;
    }

    /// <summary>
    /// Works out progress from the whole history each time, rather than keeping counters, so that changes to the config
    /// file apply to everything done before.
    /// </summary>
    public class AchievementEvaluator
    {
        private const double TOLERANCE = 0.0001;

        private readonly AchievementHistory _history;
        private readonly DateTime _until;

        private readonly ILookup<string, AchievementPlay> _careerPlays;

        /// <param name="until">Leaves out everything after this moment.</param>
        public AchievementEvaluator(AchievementHistory history, DateTime? until = null)
        {
            _history = history;
            _until = until ?? DateTime.MaxValue;
            _careerPlays = history.Plays.Where(play => play.CareerId != null).ToLookup(play => play.CareerId);
        }

        public bool IsShown(Achievement achievement) =>
            achievement.Group.AppearsAfter == null || GetProgress(achievement.Group.AppearsAfter).IsReached;

        public RuleProgress GetProgress(AchievementRule rule)
        {
            switch (rule.Count)
            {
                case AchievementCount.CareerSongs:
                case AchievementCount.TierSongs:
                case AchievementCount.Careers:
                case AchievementCount.CareerTypes:
                    return GetCareerProgress(rule);
                case AchievementCount.Challenges:
                case AchievementCount.ChallengeTypes:
                case AchievementCount.ChallengeKinds:
                    return GetChallengeProgress(rule);
                case AchievementCount.Tours:
                case AchievementCount.TourMedals:
                case AchievementCount.TourRank:
                case AchievementCount.TourTwists:
                case AchievementCount.TourPerks:
                case AchievementCount.TourBreakdowns:
                    return GetTourProgress(rule);
                case AchievementCount.Events:
                    return new RuleProgress { Value = GetEvents(rule).Count(), Target = rule.Target.Value };
                case AchievementCount.Total:
                {
                    var stat = AchievementPlay.Stats[rule.Stat];
                    return new RuleProgress { Value = GetPlays(rule).Sum(play => stat(play) ?? 0), Target = rule.Target.Value };
                }
                case AchievementCount.Best:
                {
                    var stat = AchievementPlay.Stats[rule.Stat];
                    double best = GetPlays(rule).Select(play => stat(play) ?? 0).DefaultIfEmpty(0).Max();
                    return new RuleProgress { Value = best, Target = rule.Target.Value };
                }
            }

            if (rule.Within == null)
            {
                return CountPlays(rule, GetPlays(rule));
            }

            bool bySong = rule.Within == AchievementWithin.Song;
            return GetPlays(rule)
                .GroupBy(play => bySong ? NameMatcher.GetSongKey(play.Artist, play.Title) : NameMatcher.Normalize(play.Artist))
                .Select(plays =>
                {
                    var progress = CountPlays(rule, plays);
                    progress.Subject = bySong ? plays.First().Title : plays.First().Artist;
                    return progress;
                })
                .OrderByDescending(progress => progress.Value)
                .FirstOrDefault() ?? CountPlays(rule, Enumerable.Empty<AchievementPlay>());
        }

        #region Plays

        private IEnumerable<AchievementPlay> GetPlays(AchievementRule rule) => GetPlays(rule, _history.Plays);

        private IEnumerable<AchievementPlay> GetPlays(AchievementRule rule, IEnumerable<AchievementPlay> plays) =>
            plays.Where(play => play.Date <= _until && Fits(rule, play));

        /// <summary>Whether a play passes the filters of a rule.</summary>
        public static bool Fits(AchievementRule rule, AchievementPlay play)
        {
            return play.Failed == rule.Failed &&
                (rule.Difficulty == null || play.Difficulty >= rule.Difficulty) &&
                IsAtLeast(play.Stars, rule.Stars) &&
                IsAtLeast(play.Accuracy, rule.Accuracy) &&
                IsAtLeast(play.Speed, rule.Speed) &&
                IsAtLeast(play.Minutes, rule.Minutes) &&
                IsAtLeast(play.Rating, rule.Rating) &&
                (rule.Instruments == null || rule.Instruments.Any(name => InstrumentNames.Matches(name, play.Instrument))) &&
                (rule.Decades == null || play.Year is { } year && rule.Decades.Contains(GetDecade(year))) &&
                (rule.Songs == null || rule.SongNames.Find(play.Title) != null) &&
                (rule.Artists == null || rule.ArtistNames.Find(play.Artist) != null) &&
                (rule.Games == null || rule.GameNames.Find(play.Game) != null) &&
                (rule.Genres == null || rule.GenreNames.Find(play.Genre) != null) &&
                (rule.Min == null || rule.Min.All(limit => IsAtLeast(AchievementPlay.Stats[limit.Key](play), limit.Value))) &&
                (rule.Max == null || rule.Max.All(limit =>
                    AchievementPlay.Stats[limit.Key](play) is { } value && value <= limit.Value + TOLERANCE));
        }

        private static bool IsAtLeast(double? value, double? lowest) =>
            lowest == null || value is { } known && known >= lowest - TOLERANCE;

        private static int GetDecade(int year) => year / 10 * 10;

        private static RuleProgress CountPlays(AchievementRule rule, IEnumerable<AchievementPlay> plays)
        {
            double target = rule.Target.Value;
            switch (rule.Count)
            {
                case AchievementCount.Plays:
                    // Everyone who played together has the same date
                    return new RuleProgress { Value = plays.Select(play => play.Date).Distinct().Count(), Target = target };
                case AchievementCount.Songs:
                    return CountDifferent(plays, target, rule.Artists == null ? rule.Songs?.Select(NameMatcher.GetDisplayName) : null,
                        rule.Songs != null && rule.Artists == null
                            ? play => rule.SongNames.Find(play.Title)
                            : play => NameMatcher.GetSongKey(play.Artist, play.Title));
                case AchievementCount.Artists when rule.SongsEach is { } songsEach:
                {
                    int count = plays.GroupBy(play => NameMatcher.Normalize(play.Artist)).Count(songs => songs
                        .Select(play => NameMatcher.Normalize(play.Title)).Distinct().Count() >= songsEach);
                    return new RuleProgress { Value = count, Target = target };
                }
                case AchievementCount.Artists:
                    return CountDifferent(plays, target, rule.Artists?.Select(NameMatcher.GetDisplayName), rule.Artists != null
                        ? play => rule.ArtistNames.Find(play.Artist)
                        : play => NameMatcher.Normalize(play.Artist));
                case AchievementCount.Games:
                    return CountDifferent(plays, target, rule.Games?.Select(NameMatcher.GetDisplayName), rule.Games != null
                        ? play => rule.GameNames.Find(play.Game)
                        : play => play.Game);
                case AchievementCount.Genres:
                    return CountDifferent(plays, target, rule.Genres?.Select(NameMatcher.GetDisplayName), rule.Genres != null
                        ? play => rule.GenreNames.Find(play.Genre)
                        : play => NameMatcher.Normalize(play.Genre));
                case AchievementCount.Decades:
                    return CountDifferent(plays, target, rule.Decades?.Select(decade => $"{decade}s"),
                        play => play.Year is { } year ? $"{GetDecade(year)}s" : null);
                case AchievementCount.Albums:
                    return CountDifferent(plays, target, null, play => play.FinishedAlbum);
                case AchievementCount.Venues:
                    return CountDifferent(plays, target, null, play => play.Venue);
                case AchievementCount.Instruments:
                    return CountDifferent(plays, target, rule.Instruments ?? InstrumentNames.Families,
                        play => rule.Instruments?.Find(name => InstrumentNames.Matches(name, play.Instrument)) ??
                            InstrumentNames.GetFamily(play.Instrument));
                default:
                    throw new ArgumentOutOfRangeException(nameof(rule), rule.Count, "Not a count of plays");
            }
        }

        private static RuleProgress CountDifferent<T>(IEnumerable<T> items, double target, IEnumerable<string> all,
            Func<T, string> getName)
        {
            var names = items.Select(getName).Where(name => !string.IsNullOrEmpty(name)).ToHashSet();
            var list = all?.ToList();
            return new RuleProgress
            {
                Value = names.Count,
                Target = target,
                Done = list?.Where(names.Contains).ToList(),
                Missing = list?.Where(name => !names.Contains(name)).ToList(),
            };
        }

        #endregion

        #region Careers

        private RuleProgress GetCareerProgress(AchievementRule rule)
        {
            var careers = _history.Careers.Where(career => IsOfRule(rule, career)).ToList();
            if (rule.Count is AchievementCount.CareerSongs or AchievementCount.TierSongs)
            {
                // The one closest to done; without any songs played, the first in the list
                return careers.SelectMany(career => GetSongLists(rule, career))
                    .OrderByDescending(progress => progress.Fraction)
                    .FirstOrDefault() ?? new RuleProgress();
            }

            var finished = careers.Where(career => GetSongLists(rule, career).All(progress => progress.IsReached));
            return rule.Count == AchievementCount.Careers
                ? new RuleProgress { Value = finished.Count(), Target = rule.Target.Value }
                : CountDifferent(finished, rule.Target.Value, rule.CareerTypes, career => career.Type);
        }

        private static bool IsOfRule(AchievementRule rule, CareerInfo career) =>
            (!career.IsExtra || (rule.Careers == null && rule.Instruments != null)) &&
            (rule.Careers == null || rule.Careers.Contains(career.Name, StringComparer.OrdinalIgnoreCase)) &&
            (rule.CareerTypes == null || rule.CareerTypes.Contains(career.Type));

        /// <summary>Progress in the career's main tiers together, or in each tier when the rule is about tiers.</summary>
        private IEnumerable<RuleProgress> GetSongLists(AchievementRule rule, CareerInfo career)
        {
            var done = GetPlays(rule, _careerPlays[career.Id]).Select(play => play.CareerSongId).ToHashSet();
            if (rule.Count != AchievementCount.TierSongs)
            {
                return new[]
                {
                    GetSongs(career.DisplayName, career.Tiers.Where(tier => !tier.IsBonus).SelectMany(tier => tier.Songs),
                        career.MissingSongs),
                };
            }

            return career.Tiers.Where(tier => tier.Songs.Count + tier.MissingSongs.Count >= (rule.TierSongs ?? 1))
                .Select(tier => GetSongs($"{career.DisplayName}: {tier.Name}", tier.Songs, tier.MissingSongs));

            RuleProgress GetSongs(string subject, IEnumerable<CareerSongInfo> songs, IReadOnlyList<string> missing)
            {
                var split = songs.ToLookup(song => done.Contains(song.Id), song => song.Title);
                return new RuleProgress
                {
                    Subject = subject,
                    Value = split[true].Count(),
                    Target = split[true].Count() + split[false].Count() + missing.Count,
                    Done = split[true].ToList(),
                    Missing = split[false].Concat(missing).ToList(),
                };
            }
        }

        #endregion

        #region Challenges, tours and events

        private RuleProgress GetChallengeProgress(AchievementRule rule)
        {
            var results = GetChallenges(rule);
            if (rule.Within != AchievementWithin.Week)
            {
                return CountChallenges(rule, results);
            }

            return results.GroupBy(result => result.Week)
                .Select(week =>
                {
                    var progress = CountChallenges(rule, week);
                    progress.Subject = week.Key.ToString("d MMMM yyyy");
                    return progress;
                })
                .OrderByDescending(progress => progress.Value)
                .FirstOrDefault() ?? CountChallenges(rule, Enumerable.Empty<ChallengeResult>());
        }

        private static RuleProgress CountChallenges(AchievementRule rule, IEnumerable<ChallengeResult> results) => rule.Count switch
        {
            AchievementCount.ChallengeTypes => CountDifferent(results, rule.Target.Value, rule.ChallengeTypes, result => result.Type),
            AchievementCount.ChallengeKinds => CountDifferent(results, rule.Target.Value, rule.ChallengeKinds, result => result.Kind),
            _ => CountDifferent(results, rule.Target.Value, null, result => result.ChallengeId),
        };

        private IEnumerable<ChallengeResult> GetChallenges(AchievementRule rule) => _history.Challenges.Where(result =>
            result.Date <= _until &&
            (rule.ChallengeKinds == null || rule.ChallengeKinds.Contains(result.Kind)) &&
            (rule.ChallengeTypes == null || rule.ChallengeTypes.Contains(result.Type)) &&
            (!rule.OneShot || result.OneShot) &&
            (rule.Difficulty == null || result.Difficulty >= rule.Difficulty) &&
            (rule.Stars == null || result.Stars >= rule.Stars) &&
            (rule.MaxRetries == null || result.RetriesUsed <= rule.MaxRetries) &&
            (rule.MaxStrikes == null || result.StrikesUsed <= rule.MaxStrikes));

        private RuleProgress GetTourProgress(AchievementRule rule)
        {
            var results = GetTours(rule);
            double target = rule.Target.Value;
            return rule.Count switch
            {
                AchievementCount.TourRank => new RuleProgress
                {
                    Value = results.Select(result => result.Rank).DefaultIfEmpty(0).Max(), Target = target,
                },
                AchievementCount.TourBreakdowns => new RuleProgress { Value = results.Count(), Target = target },
                AchievementCount.TourTwists => CountDifferent(results.SelectMany(result => result.Twists), target, null, id => id),
                AchievementCount.TourPerks => CountDifferent(results.SelectMany(result => result.Perks), target, null, id => id),
                _ => CountDifferent(results, target, null, result => result.TourId),
            };
        }

        private IEnumerable<TourResult> GetTours(AchievementRule rule) => _history.Tours.Where(result =>
            result.Date <= _until &&
            (rule.Count switch
            {
                AchievementCount.Tours => result.Finished,
                AchievementCount.TourMedals => result.Medals.Count > 0,
                AchievementCount.TourBreakdowns => result.LostAtEnd,
                _ => true,
            }) &&
            (rule.Tours == null || rule.Tours.Contains(result.TourId)) &&
            (rule.Medal == null || result.Medals.Contains(rule.Medal)) &&
            (rule.Difficulty == null || result.Difficulty >= rule.Difficulty) &&
            (!rule.NoUpgrades || result.NoUpgrades) &&
            (!rule.AlwaysBold || result.AlwaysBold));

        private IEnumerable<AchievementEvent> GetEvents(AchievementRule rule) =>
            _history.Events.Where(item => item.Date <= _until && item.Name == rule.Event);

        #endregion

        /// <summary>
        /// Finds out when a rule was first reached, and with what. Progress never goes down as time passes, so this can
        /// search by halves. Null if it isn't reached.
        /// </summary>
        public static AchievementUnlock FindUnlock(AchievementHistory history, AchievementRule rule)
        {
            if (!new AchievementEvaluator(history).GetProgress(rule).IsReached)
            {
                return null;
            }

            var dates = history.Plays.Select(play => play.Date)
                .Concat(history.Challenges.Select(result => result.Date))
                .Concat(history.Tours.Select(result => result.Date))
                .Concat(history.Events.Select(item => item.Date))
                .Distinct().OrderBy(date => date).ToList();
            int first = 0;
            int last = dates.Count - 1;
            while (first < last)
            {
                int middle = (first + last) / 2;
                if (new AchievementEvaluator(history, dates[middle]).GetProgress(rule).IsReached)
                {
                    last = middle;
                }
                else
                {
                    first = middle + 1;
                }
            }

            return Describe(history, rule, dates[first]);
        }

        private static AchievementUnlock Describe(AchievementHistory history, AchievementRule rule, DateTime date)
        {
            if (rule.IsOfChallenge)
            {
                var results = new AchievementEvaluator(history).GetChallenges(rule).Where(result => result.Date == date).ToList();
                return new AchievementUnlock
                {
                    Date = date,
                    Players = JoinNames(results.Select(result => result.PlayerName)),
                    Song = results.FirstOrDefault()?.Name,
                };
            }

            if (rule.IsOfTour)
            {
                var results = new AchievementEvaluator(history).GetTours(rule).Where(result => result.Date == date).ToList();
                return new AchievementUnlock
                {
                    Date = date,
                    Players = JoinNames(results.Select(result => result.PlayerName)),
                    Song = results.FirstOrDefault()?.Name,
                };
            }

            if (rule.Count == AchievementCount.Events)
            {
                var events = history.Events.Where(item => item.Date == date && item.Name == rule.Event);
                return new AchievementUnlock { Date = date, Players = JoinNames(events.Select(item => item.PlayerName)) };
            }

            var plays = history.Plays.Where(play => play.Date == date && Fits(rule, play)).ToList();
            if (rule.Count == AchievementCount.Best)
            {
                var stat = AchievementPlay.Stats[rule.Stat];
                plays = plays.Where(play => IsAtLeast(stat(play), rule.Target)).ToList();
            }

            var song = plays.FirstOrDefault();
            return new AchievementUnlock
            {
                Date = date,
                Players = JoinNames(plays.Select(play => play.PlayerName)),
                Song = song?.Title,
                Artist = song?.Artist,
            };
        }

        private static string JoinNames(IEnumerable<string> names) =>
            string.Join(", ", names.Where(name => !string.IsNullOrEmpty(name)).Distinct());
    }
}
