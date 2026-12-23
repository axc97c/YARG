using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using YARG.BaseGames;
using YARG.Challenges;
using YARG.Localization;

namespace YARG.Menu.Challenges
{
    /// <summary>A heading on the challenge list with the challenges under it.</summary>
    public class ChallengeSection
    {
        public string                 Title;
        public bool                   StartsFolded;
        /// <summary>All of them, including those in <see cref="Sections"/>.</summary>
        public List<Challenge>        Challenges;
        /// <summary>The smaller sections the challenges are divided into; null for none.</summary>
        public List<ChallengeSection> Sections;
    }

    /// <summary>
    /// The grouping and wording of the two challenge pages. A null status means nobody has joined, so only the
    /// challenge itself is described.
    /// </summary>
    public static class ChallengeText
    {
        private const string KEY = "Menu.Challenges.";
        private const string SEPARATOR = "  ·  ";

        /// <summary>
        /// The live challenges by kind, and the ones from this week that are over. Ones that haven't started and
        /// empty sections are left out.
        /// </summary>
        public static List<ChallengeSection> GetSections(IEnumerable<Challenge> challenges, DateTime now)
        {
            var started = challenges.Where(challenge => challenge.HasStarted(now)).ToList();

            ChallengeSection Section(string key, Func<Challenge, bool> belongs) => new()
            {
                Title = Localize.Key(KEY + key),
                Challenges = started.Where(belongs).ToList(),
            };
            ChallengeSection Live(string key, ChallengeKind kind) =>
                Section(key, challenge => challenge.Kind == kind && challenge.IsLive(now));

            var sections = new List<ChallengeSection>
            {
                Live("Sections.Today", ChallengeKind.Daily),
                Section("Sections.Earlier", challenge => !challenge.IsLive(now) && challenge.Start >= GetMonday(now)),
                Live("Sections.ThisWeek", ChallengeKind.Weekly),
                Live("Sections.Long", ChallengeKind.Long),
            };
            sections.RemoveAll(section => section.Challenges.Count == 0);
            return sections;
        }

        /// <summary>
        /// The challenges from before this week that are over, by quarter and then by the week they started in,
        /// newest first; null if there are none.
        /// </summary>
        public static ChallengeSection GetPast(IEnumerable<Challenge> challenges, DateTime now)
        {
            var quarters = challenges
                .Where(challenge => challenge.HasStarted(now) && !challenge.IsLive(now) && challenge.Start < GetMonday(now))
                .GroupBy(challenge => GetMonday(challenge.Start))
                .OrderByDescending(week => week.Key)
                .GroupBy(week => GetQuarter(week.Key), week => new ChallengeSection
                {
                    Title = Localize.KeyFormat(KEY + "Sections.Week", FormatDate(week.Key, "d MMMM yyyy")),
                    StartsFolded = true,
                    Challenges = week.OrderByDescending(challenge => challenge.Kind)
                        .ThenBy(challenge => challenge.Start)
                        .ToList(),
                })
                .Select(quarter => Join(quarter.Key, quarter.ToList()))
                .ToList();
            return quarters.Count == 0 ? null : Join(Localize.Key(KEY + "Sections.Past"), quarters);
        }

        private static ChallengeSection Join(string title, List<ChallengeSection> sections) => new()
        {
            Title = title,
            StartsFolded = true,
            Challenges = sections.SelectMany(section => section.Challenges).ToList(),
            Sections = sections,
        };

        /// <summary>The quarter that holds most of the week.</summary>
        private static string GetQuarter(DateTime monday)
        {
            var thursday = monday.AddDays(3);
            return Localize.KeyFormat(KEY + "Sections.Quarter", (thursday.Month + 2) / 3, thursday.Year);
        }

        private static DateTime GetMonday(DateTime date) => date.Date.AddDays(-(((int) date.DayOfWeek + 6) % 7));

        /// <summary>Such as "Marathon: Eighties Night"; dailies go by their weekday.</summary>
        public static string GetTitle(Challenge challenge) => Localize.KeyFormat(KEY + "Title",
            challenge.Kind == ChallengeKind.Daily ? FormatDate(challenge.Start, "dddd") : challenge.Type, challenge.Name);

        /// <summary>The short status at the end of a list row.</summary>
        public static string GetStatus(Challenge challenge, ChallengeStatus status, DateTime now)
        {
            if (status?.CompletedAt != null)
            {
                return Localize.Key(KEY + "Status.Done");
            }

            if (!challenge.IsPlayable)
            {
                return Localize.Key(KEY + "Status.SongsMissing");
            }

            if (status == null || status.Attempts == 0)
            {
                return !challenge.IsLive(now) ? Localize.Key(KEY + "Status.NotPlayed")
                    : challenge.Start.Date == now.Date ? Localize.Key(KEY + "Status.New")
                    : GetTimeLeft(challenge, now);
            }

            var limits = challenge.Limits;
            var progress = status.Progress;
            if (limits.Run)
            {
                return status.CanContinue ? Localize.Key(KEY + "Status.InProgress")
                    : status.IsUsedUp(challenge) ? Localize.Key(KEY + "Status.Failed")
                    : Count("Progress.Attempts", status.Attempts);
            }

            if (limits.Stars is { } stars)
            {
                return Localize.KeyFormat(KEY + "Status.Stars", progress.Stars, stars);
            }

            if (limits.Goals is { } goals)
            {
                return Localize.KeyFormat(KEY + "Status.Goals", progress.GoalCount, goals);
            }

            return limits.FiveStarSongs is { } songs
                ? Localize.KeyFormat(KEY + "Status.Songs", progress.FiveStarSongs, songs)
                : Localize.KeyFormat(KEY + (challenge.HasRounds ? "Status.Rounds" : "Status.Songs"), CountDone(progress), challenge.Songs.Count);
        }

        /// <summary>How many of a section's challenges are done, or without a player how many it has.</summary>
        public static string GetSectionStatus(ChallengeSection section, Dictionary<string, ChallengeStatus> statuses) =>
            statuses == null
                ? Count("Sections.Count", section.Challenges.Count)
                : Localize.KeyFormat(KEY + "Sections.Done",
                    section.Challenges.Count(challenge => statuses[challenge.Id].CompletedAt != null),
                    section.Challenges.Count);

        /// <summary>What a section holds: its challenges, or how far each of its smaller sections is.</summary>
        public static string GetSectionDetails(ChallengeSection section, Dictionary<string, ChallengeStatus> statuses) =>
            GetSectionStatus(section, statuses) + "\n\n" + string.Join("\n", section.Sections == null
                ? section.Challenges.Select(GetTitle)
                : section.Sections.Select(part => part.Title + SEPARATOR + GetSectionStatus(part, statuses)));

        public static string GetTimeLeft(Challenge challenge, DateTime now)
        {
            int days = (challenge.End.Date - now.Date).Days;
            return days switch
            {
                < 0 => Localize.KeyFormat(KEY + "Dates.Ended", FormatDate(challenge.End)),
                0   => Localize.Key(KEY + "Dates.LastDay"),
                _   => Count("Dates.DaysLeft", days),
            };
        }

        /// <summary>The targets and restrictions, from the limits rather than the hand-written description.</summary>
        public static string GetGoal(Challenge challenge)
        {
            var limits = challenge.Limits;
            int songs = challenge.Songs.Count;
            bool ordered = limits.Run && limits.Minutes == null;
            var parts = new List<string>();

            if (limits.Stars is { } stars)
            {
                parts.Add(Localize.KeyFormat(KEY + "Goal.Stars", stars, songs * 5));
            }

            if (limits.FiveStarSongs is { } fiveStarSongs)
            {
                parts.Add(Localize.KeyFormat(KEY + "Goal.FiveStarSongs", fiveStarSongs, songs));
            }

            if (limits.Goals is { } goals)
            {
                parts.Add(Localize.KeyFormat(KEY + "Goal.Goals", goals, challenge.Goals.Count));
            }

            // Stars on the only song say all there is to do.
            if (limits.MinStars is { } onlyStars && songs == 1)
            {
                parts.Add(Localize.KeyFormat(KEY + "Goal.MinStars.One", onlyStars));
            }
            else if (challenge.IsSpeedLadder)
            {
                parts.Add(Localize.KeyFormat(KEY + "Goal.Speeds", songs, ChallengeMessages.FormatSpeed(challenge.Songs[^1])));
            }
            else if (challenge.HasRounds)
            {
                parts.Add(Localize.KeyFormat(KEY + "Goal.Rounds", songs));
            }
            else if (ordered || parts.Count == 0)
            {
                parts.Add(Count("Goal.Finish", songs));
            }

            if (limits.MinStars is { } minStars && songs > 1)
            {
                parts.Add(Localize.KeyFormat(KEY + (challenge.IsSpeedLadder ? "Goal.MinStars.Speeds" : "Goal.MinStars.Many"),
                    minStars));
            }

            if (limits.Minutes is { } minutes)
            {
                parts.Add(Count("Goal.Minutes", minutes));
            }

            if (limits.Accuracy is { } accuracy)
            {
                parts.Add(Localize.KeyFormat(KEY + "Goal.Accuracy", accuracy));
            }

            if (limits.MissPercent is { } missPercent)
            {
                parts.Add(Localize.KeyFormat(KEY + "Goal.Misses", missPercent));
            }

            if (limits.NoStarPower)
            {
                parts.Add(Localize.Key(KEY + "Goal.NoStarPower"));
            }

            if (limits.SharedMeter)
            {
                parts.Add(Localize.Key(KEY + "Goal.SharedMeter"));
            }

            if (limits.Strikes is { } strikes)
            {
                parts.Add(Count("Goal.Strikes", strikes));
            }
            else if (ordered)
            {
                parts.Add(limits.Retries is > 0 and { } retries
                    ? Count("Goal.Retries", retries)
                    : Localize.Key(KEY + "Goal.OneTry"));
            }

            if (limits.OneShot)
            {
                parts.Add(Localize.Key(KEY + "Goal.OneShot"));
            }

            return Localize.KeyFormat(KEY + "Goal.Goal", string.Join(", ", parts));
        }

        /// <summary>Days left, attempts and completion, on one line.</summary>
        public static string GetState(Challenge challenge, ChallengeStatus status, DateTime now)
        {
            var parts = new List<string> { GetTimeLeft(challenge, now) };
            if (status != null)
            {
                parts.Add(status.Attempts == 0
                    ? Localize.Key(KEY + "Progress.NoAttempts")
                    : Count("Progress.Attempts", status.Attempts));
            }

            if (status?.CompletedAt is { } completed)
            {
                parts.Add(Localize.KeyFormat(
                    KEY + (completed.Date > challenge.End.Date ? "Dates.CompletedLate" : "Dates.Completed"),
                    FormatDate(completed)));
            }

            return string.Join(SEPARATOR, parts);
        }

        /// <summary>
        /// The state of the run under way, or how the last one ended and what starts the next. Empty for open
        /// challenges.
        /// </summary>
        public static string GetRunState(Challenge challenge, ChallengeStatus status)
        {
            var limits = challenge.Limits;
            if (!limits.Run)
            {
                return string.Empty;
            }

            var progress = status?.Progress;
            var parts = new List<string>();
            if (status is { CanContinue: true })
            {
                parts.Add(Localize.KeyFormat(KEY + "Run.UnderWay", status.Run.Difficulty.ToLocalizedName()));
                if (limits.Minutes is { } minutes)
                {
                    parts.Add(Localize.KeyFormat(KEY + "Run.TimeLeft",
                        ChallengeMessages.FormatTimeLeft(minutes, progress.SecondsPlayed)));
                }
                else
                {
                    parts.Add(challenge.IsSpeedLadder
                        ? Localize.KeyFormat(KEY + "Run.NextSpeed", ChallengeMessages.FormatSpeed(challenge.Songs[progress.NextSong]))
                        : Localize.KeyFormat(KEY + (challenge.HasRounds ? "Run.NextRound" : "Run.NextSong"), progress.NextSong + 1, challenge.Songs.Count));
                }

                if (limits.SharedMeter && progress.Meter != null)
                {
                    parts.Add(Localize.KeyFormat(KEY + "Run.Meter", ChallengeMessages.FormatMeter(progress)));
                }

                if (limits.Retries is { } retries)
                {
                    parts.Add(Localize.KeyFormat(KEY + "Run.Retries", progress.RetriesUsed, retries));
                }

                if (limits.Strikes is { } strikes)
                {
                    parts.Add(Localize.KeyFormat(KEY + "Run.Strikes", progress.StrikesUsed, strikes));
                }

                if (ChallengeProgress.GetMissBudget(challenge, status.Run.Difficulty) is { } budget)
                {
                    parts.Add(Count("Run.MissesLeft", budget - progress.Misses));
                }

                return string.Join(SEPARATOR, parts);
            }

            if (status?.Run != null)
            {
                parts.Add(progress.GoalMet ? Localize.Key(KEY + "Run.LastCompleted")
                    : limits.Minutes != null
                        ? challenge.Songs.Count == 1
                            ? Localize.Key(KEY + "Run.LastTimeUp")
                            : Localize.KeyFormat(KEY + "Run.LastScore", GetProgress(challenge, progress))
                    : challenge.IsSpeedLadder
                        ? Localize.KeyFormat(KEY + "Run.LastEndedSpeed",
                            ChallengeMessages.FormatSpeed(challenge.Songs[progress.LastSong]))
                        : Localize.KeyFormat(KEY + (challenge.HasRounds ? "Run.LastEndedRound" : "Run.LastEnded"), progress.LastSong + 1, challenge.Songs.Count));
            }

            parts.Add(Localize.Key(KEY + (status != null && status.IsUsedUp(challenge) ? "Run.UsedUp"
                : challenge.Songs.Count == 1 || challenge.IsSpeedLadder ? "Run.StartOnly"
                : limits.Minutes != null ? "Run.StartAny"
                : "Run.StartFirst")));
            return string.Join(SEPARATOR, parts);
        }

        /// <summary>Stars towards the goal and songs done.</summary>
        private static string GetProgress(Challenge challenge, ChallengeProgress progress)
        {
            var parts = new List<string>();
            if (challenge.Limits.Stars is { } stars)
            {
                parts.Add(Localize.KeyFormat(KEY + "Progress.Stars", progress.Stars, stars));
            }

            if (challenge.Limits.FiveStarSongs is { } fiveStarSongs)
            {
                parts.Add(Localize.KeyFormat(KEY + "Progress.FiveStarSongs", progress.FiveStarSongs, fiveStarSongs));
            }

            // How many of the offered songs were used says nothing about a checklist.
            if (challenge.Limits.Goals is { } goals)
            {
                return Localize.KeyFormat(KEY + "Progress.Goals", progress.GoalCount, goals);
            }

            parts.Add(Localize.KeyFormat(KEY + (challenge.HasRounds ? "Progress.RoundsDone" : "Progress.SongsDone"), CountDone(progress), challenge.Songs.Count));
            return string.Join(", ", parts);
        }

        /// <summary>What the congratulations screen says below the title: the result, the attempts and the total.</summary>
        /// <param name="completed">How many challenges the player has completed.</param>
        public static string GetCongratulations(Challenge challenge, ChallengeStatus status, int completed) =>
            string.Join("\n",
                GetProgress(challenge, status.Progress),
                Count("Progress.Attempts", status.Attempts),
                Count("Progress.Completed", completed));

        /// <summary>Everything the list's details panel shows below the title.</summary>
        public static string GetDetails(Challenge challenge, ChallengeStatus status, DateTime now)
        {
            string start = FormatDate(challenge.Start);
            string dates = challenge.Start.Date == challenge.End.Date
                ? start
                : Localize.KeyFormat(KEY + "Dates.Range", start, FormatDate(challenge.End));

            var lines = new List<string>
            {
                challenge.Type + SEPARATOR + dates,
                GetState(challenge, status, now),
                "",
                challenge.Description,
                GetGoal(challenge),
                "",
            };

            if (status != null)
            {
                lines.Add(challenge.Limits.Run ? GetRunState(challenge, status) : GetProgress(challenge, status.Progress));
                lines.Add("");
            }

            if (!challenge.IsPlayable)
            {
                lines.Add(GetMissingSongs(challenge));
                lines.Add("");
            }

            if (challenge.Limits.Goals != null)
            {
                lines.AddRange(challenge.Goals.Select((goal, index) =>
                    status != null && status.Progress.GoalsDone[index] ? $"<s>{goal.Text}</s>" : goal.Text));
                return string.Join("\n", lines);
            }

            bool numbered = challenge.Limits.Run && challenge.Limits.Minutes == null;
            lines.AddRange(challenge.Songs.Select((song, index) =>
            {
                BaseGameCatalog.TryGetCoverArtist(song.Artist, out string artist);
                string line = numbered ? $"{index + 1}. {artist}" : artist;
                return song.Entry == null
                    ? $"<color=#808080>{line}  {song.Title}</color>"
                    : $"{line}  <color=#FFE04A>{song.Title}</color>" +
                        "  " + ChallengeMessages.GetVariant(song);
            }));

            return string.Join("\n", lines);
        }

        public static string GetMissingSongs(Challenge challenge) =>
            Count("SongsMissing", challenge.Songs.Count(song => song.Entry == null));

        /// <summary>Songs with a result that counts.</summary>
        public static int CountDone(ChallengeProgress progress) => progress.SongStars.Count(stars => stars != null);

        private static string FormatDate(DateTime date, string format = "d MMMM") =>
            date.ToString(format, CultureInfo.InvariantCulture);

        /// <summary>Picks the singular or plural text for an amount.</summary>
        private static string Count(string key, float amount) => amount == 1
            ? Localize.Key(KEY + key + ".One")
            : Localize.KeyFormat(KEY + key + ".Many", amount);
    }
}
