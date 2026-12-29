using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using YARG.Core;

namespace YARG.Achievements
{
    /// <summary>How much it takes to reach an achievement's last step.</summary>
    public enum AchievementLevel
    {
        Early,
        Steady,
        Tough,
    }

    /// <summary>What a rule counts up to its target.</summary>
    public enum AchievementCount
    {
        /// <summary>Plays that fit the filters.</summary>
        Plays,

        // Different ones among the plays that fit. With a list of them as a filter, that list is what has to be collected.
        Songs,
        Artists,
        Games,
        Genres,
        Decades,
        Albums,
        Venues,
        /// <summary>Guitar, bass, drums, vocals and keys; variants of one, such as pro drums, count as the same.</summary>
        Instruments,

        /// <summary>The sum of <see cref="AchievementRule.Stat"/> over the plays that fit.</summary>
        Total,
        /// <summary>The highest <see cref="AchievementRule.Stat"/> of the plays that fit.</summary>
        Best,

        /// <summary>Songs of the career that is closest to finished, bonus tiers left out. The target is all of them.</summary>
        CareerSongs,
        /// <summary>Songs of the career tier that is closest to finished. The target is all of them.</summary>
        TierSongs,
        /// <summary>Finished careers.</summary>
        Careers,
        /// <summary>Different kinds of finished careers, see <see cref="AchievementRule.CareerTypes"/>.</summary>
        CareerTypes,

        // Different ones among the completed challenges that fit
        Challenges,
        ChallengeTypes,
        ChallengeKinds,

        /// <summary>Things that happened outside a song, by <see cref="AchievementRule.Event"/>.</summary>
        Events,

        // Hidden until the results of Tour can be read
        Tours,
        TourMedals,
        TourRank,
        TourTwists,
        TourPerks,
        TourBreakdowns,
    }

    /// <summary>Count for each song, artist or week apart, and take the best one.</summary>
    public enum AchievementWithin
    {
        Song,
        Artist,
        /// <summary>Challenges only: the week they started in.</summary>
        Week,
    }

    /// <summary>What one step needs. Filters that aren't set don't apply.</summary>
    public class AchievementRule
    {
        public AchievementCount Count;
        /// <summary>Not used for <see cref="AchievementCount.CareerSongs"/> and <see cref="AchievementCount.TierSongs"/>.</summary>
        public double?          Target;
        public AchievementWithin? Within;
        /// <summary>A name from <see cref="AchievementPlay.Stats"/>.</summary>
        public string           Stat;
        /// <summary>Only artists with this many different songs count. For <see cref="AchievementCount.Artists"/>.</summary>
        public int?             SongsEach;

        // Names can have other spellings after them, separated by "|"
        /// <summary>Song titles.</summary>
        public List<string> Songs;
        public List<string> Artists;
        /// <summary>Folder names of official games.</summary>
        public List<string> Games;
        public List<string> Genres;
        /// <summary>Such as 1960.</summary>
        public List<int>    Decades;
        /// <summary>See <see cref="InstrumentNames"/>.</summary>
        public List<string> Instruments;

        /// <summary>This difficulty or a higher one.</summary>
        public Difficulty? Difficulty;
        /// <summary>At least this many; 6 is gold.</summary>
        public int?    Stars;
        /// <summary>At least this percentage.</summary>
        public double? Accuracy;
        /// <summary>At least this percentage of normal speed.</summary>
        public double? Speed;
        /// <summary>At least this long.</summary>
        public double? Minutes;
        /// <summary>At least this hard for the instrument, 0-6.</summary>
        public int?    Rating;
        /// <summary>Failed songs instead of finished ones.</summary>
        public bool    Failed;

        // Lowest and highest value of any stat, by name
        public Dictionary<string, double> Min;
        public Dictionary<string, double> Max;

        /// <summary>Folder names of careers.</summary>
        public List<string> Careers;
        /// <summary>"Guitar Hero", "Rock Band", "Other" (other official games), "Rock Hero" (our own sets) or "Custom".</summary>
        public List<string> CareerTypes;
        /// <summary>Only career tiers of at least this many songs.</summary>
        public int?         TierSongs;

        /// <summary>"Daily", "Weekly" or "Long".</summary>
        public List<string> ChallengeKinds;
        /// <summary>Such as "The Wall".</summary>
        public List<string> ChallengeTypes;
        public bool         OneShot;
        /// <summary>At most this many retries used.</summary>
        public int?         MaxRetries;
        /// <summary>At most this many strikes.</summary>
        public int?         MaxStrikes;

        public string Event;

        // For the counts of Tour
        /// <summary>Tours by id.</summary>
        public List<string> Tours;
        /// <summary>This medal or a better one, as named in the Tour files.</summary>
        public string       Medal;
        /// <summary>Only runs without any upgrade.</summary>
        public bool         NoUpgrades;
        /// <summary>Only runs that picked the Bold song every time there was one.</summary>
        public bool         AlwaysBold;

        [JsonIgnore]
        public bool IsOfTour => Count >= AchievementCount.Tours;

        [JsonIgnore]
        public bool IsOfCareer => Count is AchievementCount.CareerSongs or AchievementCount.TierSongs or
            AchievementCount.Careers or AchievementCount.CareerTypes;

        [JsonIgnore]
        public bool IsOfChallenge => Count is AchievementCount.Challenges or AchievementCount.ChallengeTypes or
            AchievementCount.ChallengeKinds;

        /// <summary>The target comes from the career itself.</summary>
        [JsonIgnore]
        public bool HasOwnTarget => Count is AchievementCount.CareerSongs or AchievementCount.TierSongs;

        private NameList _songs;
        private NameList _artists;
        private NameList _games;
        private NameList _genres;

        [JsonIgnore]
        public NameList SongNames => _songs ??= new NameList(Songs);
        [JsonIgnore]
        public NameList ArtistNames => _artists ??= new NameList(Artists);
        [JsonIgnore]
        public NameList GameNames => _games ??= new NameList(Games);
        [JsonIgnore]
        public NameList GenreNames => _genres ??= new NameList(Genres);
    }

    public class AchievementStep
    {
        /// <summary>What to do for this step.</summary>
        public string          Text;
        public AchievementRule Rule;
    }

    public class Achievement
    {
        /// <summary>Unlocks are saved against this, so it must never change or be reused.</summary>
        public string           Id;
        public string           Name;
        public string           Text;
        /// <summary>Shown instead of the name and text of a secret until it is unlocked.</summary>
        public string           Hint;
        public AchievementGroup Group;
        public AchievementLevel Level;
        /// <summary>A file in the "icons" folder.</summary>
        public string           Icon;
        public List<AchievementStep> Steps = new();
    }

    public class AchievementGroup
    {
        public string          Name;
        /// <summary>Its achievements only show their hint.</summary>
        public bool            Secret;
        /// <summary>The group stays out of the list and the total until this is reached; null to always show it.</summary>
        public AchievementRule AppearsAfter;
    }

    /// <summary>The names config files use for instruments.</summary>
    public static class InstrumentNames
    {
        public static readonly IReadOnlyList<string> Families = new[] { "guitar", "bass", "drums", "vocals", "keys" };

        private static readonly Dictionary<string, Func<Instrument, bool>> Names = new(StringComparer.OrdinalIgnoreCase)
        {
            ["guitar"] = instrument => GetFamily(instrument) == "guitar",
            ["bass"] = instrument => GetFamily(instrument) == "bass",
            ["drums"] = instrument => GetFamily(instrument) == "drums",
            ["vocals"] = instrument => GetFamily(instrument) == "vocals",
            ["keys"] = instrument => GetFamily(instrument) == "keys",
            ["rhythm"] = instrument => instrument is Instrument.FiveFretRhythm or Instrument.SixFretRhythm,
            ["coop"] = instrument => instrument is Instrument.FiveFretCoopGuitar or Instrument.SixFretCoopGuitar,
            ["proDrums"] = instrument => instrument is Instrument.ProDrums or Instrument.EliteDrums,
            ["proKeys"] = instrument => instrument == Instrument.ProKeys,
        };

        public static bool IsKnown(string name) => Names.ContainsKey(name);

        public static bool Matches(string name, Instrument instrument) => Names[name](instrument);

        /// <summary>One of <see cref="Families"/>; null for anything else.</summary>
        public static string GetFamily(Instrument instrument) => instrument switch
        {
            Instrument.FiveFretGuitar or Instrument.FiveFretRhythm or Instrument.FiveFretCoopGuitar or
                Instrument.SixFretGuitar or Instrument.SixFretRhythm or Instrument.SixFretCoopGuitar or
                Instrument.ProGuitar_17Fret or Instrument.ProGuitar_22Fret => "guitar",
            Instrument.FiveFretBass or Instrument.SixFretBass or
                Instrument.ProBass_17Fret or Instrument.ProBass_22Fret => "bass",
            Instrument.FourLaneDrums or Instrument.ProDrums or Instrument.FiveLaneDrums or Instrument.EliteDrums => "drums",
            Instrument.Vocals or Instrument.Harmony or Instrument.PartyVocals => "vocals",
            Instrument.Keys or Instrument.SixLaneKeys or Instrument.ProKeys => "keys",
            _ => null,
        };
    }
}
