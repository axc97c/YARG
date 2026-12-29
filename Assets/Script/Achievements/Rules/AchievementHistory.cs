using System;
using System.Collections.Generic;
using System.Linq;

namespace YARG.Achievements
{
    /// <summary>A career that can be finished, as far as achievements need to know it.</summary>
    public class CareerInfo
    {
        public string Id;
        /// <summary>The folder name, which config files refer to.</summary>
        public string Name;
        public string DisplayName;
        /// <summary>"Guitar Hero", "Rock Band", "Other" (other official games), "Rock Hero" (our own sets) or "Custom".</summary>
        public string Type;
        /// <summary>One more career of a set, such as its bass career. Only counts for rules about an instrument.</summary>
        public bool IsExtra;
        public List<CareerTierInfo> Tiers = new();
        /// <summary>
        /// Songs of the main tiers that aren't in the library now, such as those hidden by a setting. Without these a
        /// career could be unlocked for good without them.
        /// </summary>
        public IReadOnlyList<string> MissingSongs = Array.Empty<string>();
    }

    public class CareerTierInfo
    {
        public string Id;
        public string Name;
        public bool   IsBonus;
        public List<CareerSongInfo> Songs = new();
        /// <inheritdoc cref="CareerInfo.MissingSongs"/>
        public IReadOnlyList<string> MissingSongs = Array.Empty<string>();
    }

    public class CareerSongInfo
    {
        public string Id;
        public string Title;
        public string Artist;
    }

    /// <summary>A challenge one player reached the goal of. A run challenge has one for every run that did.</summary>
    public class ChallengeResult
    {
        public string   ChallengeId;
        public string   Name;
        /// <summary>"Daily", "Weekly" or "Long".</summary>
        public string   Kind;
        /// <summary>Such as "The Wall".</summary>
        public string   Type;
        /// <summary>The Monday of the week it started in.</summary>
        public DateTime Week;
        public DateTime Date;
        public Guid     PlayerId;
        public string   PlayerName;
        /// <summary>The lowest difficulty any of its songs was finished on.</summary>
        public YARG.Core.Difficulty Difficulty;
        public int      Stars;
        public int      RetriesUsed;
        public int      StrikesUsed;
        /// <summary>It allows a single attempt, ever.</summary>
        public bool     OneShot;
    }

    /// <summary>One run of a tour, also when it is still going on or ended early.</summary>
    public class TourResult
    {
        public string   TourId;
        public string   Name;
        /// <summary>When it ended, or now if it hasn't.</summary>
        public DateTime Date;
        public string   PlayerName;
        public YARG.Core.Difficulty Difficulty;
        /// <summary>Played to the end.</summary>
        public bool     Finished;
        /// <summary>The ids of the medal it earned and of all lower ones.</summary>
        public IReadOnlyList<string> Medals = Array.Empty<string>();
        public bool     NoUpgrades;
        /// <summary>The Bold song was picked every time there was one, and there was at least one.</summary>
        public bool     AlwaysBold;
        /// <summary>The run ended by failing its last gig.</summary>
        public bool     LostAtEnd;
        /// <summary>The ids of the twists a gig was finished under.</summary>
        public IReadOnlyList<string> Twists = Array.Empty<string>();
        /// <summary>The ids of the perks that were held at any time.</summary>
        public IReadOnlyList<string> Perks = Array.Empty<string>();
        /// <summary>The rank of the player now. Only filled in for their last run that ended.</summary>
        public int      Rank;
    }

    /// <summary>Something that happened outside a song, such as watching the credits. Saved in the score database.</summary>
    public class AchievementEvent
    {
        public int      Id         { get; set; }
        public string   Name       { get; set; }
        public DateTime Date       { get; set; }
        /// <summary>Empty when nobody had joined.</summary>
        public string   PlayerName { get; set; }
    }

    /// <summary>Everything achievements are worked out from: what everyone on this PC has done.</summary>
    public class AchievementHistory
    {
        private readonly List<AchievementPlay> _plays = new();
        private readonly Dictionary<(Guid, string), bool> _lastFailed = new();
        private readonly Dictionary<(Guid, string, YARG.Core.Instrument), int> _bestScores = new();

        /// <summary>The plays that count, oldest first.</summary>
        public IReadOnlyList<AchievementPlay> Plays => _plays;

        public IReadOnlyList<CareerInfo> Careers = Array.Empty<CareerInfo>();
        public IReadOnlyList<ChallengeResult> Challenges = Array.Empty<ChallengeResult>();
        public IReadOnlyList<TourResult> Tours = Array.Empty<TourResult>();
        public IReadOnlyList<AchievementEvent> Events = Array.Empty<AchievementEvent>();

        /// <summary>Adds a play, which must not be older than the ones before it. Those that don't count are ignored.</summary>
        public void Add(AchievementPlay play)
        {
            if (!play.Counts)
            {
                return;
            }

            string song = NameMatcher.GetSongKey(play.Artist, play.Title);
            play.AfterFail = _lastFailed.TryGetValue((play.PlayerId, song), out bool failed) && failed;
            _lastFailed[(play.PlayerId, song)] = play.Failed;

            if (!play.Failed && play.Score is { } score)
            {
                var key = (play.PlayerId, song, play.Instrument);
                bool played = _bestScores.TryGetValue(key, out int best);
                play.BeatBest = played && score > best;
                _bestScores[key] = played ? Math.Max(best, score) : score;
            }

            _plays.Add(play);
        }

        public void AddRange(IEnumerable<AchievementPlay> plays)
        {
            foreach (var play in plays.OrderBy(play => play.Date).ThenBy(play => play.Id))
            {
                Add(play);
            }
        }
    }
}
