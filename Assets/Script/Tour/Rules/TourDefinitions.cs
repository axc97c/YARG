using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using YARG.Core;
using YARG.Core.Song;

namespace YARG.Tour
{
    // The contents of the files in Data/tours, described in docs/tour.md. Ids are saved with progress, so they must
    // never change.

    /// <summary>rules.json: everything that is the same for all tours.</summary>
    [JsonObject(ItemRequired = Required.Always)]
    public class TourRules
    {
        public TourHealthRules Health = new();
        /// <summary>How much more or less health misses cost on each difficulty.</summary>
        public Dictionary<Difficulty, float> DifficultyDamage = new();
        public TourStartRules Start = new();
        public TourSongRules  Songs = new();
        public TourTipRules   Tips  = new();
        public TourPerkRules  Perks = new();
        public TourShopRules  Shop  = new();
        /// <summary>From lowest to highest.</summary>
        public List<TourMedal> Medals = new();
        public TourFanRules Fans = new();
        /// <summary>The fans in total that each rank needs, starting with rank 1.</summary>
        public List<int> Ranks = new();
        public List<TourUpgrade> Upgrades = new();
    }

    [JsonObject(ItemRequired = Required.Always)]
    public class TourHealthRules
    {
        public float Start;
        /// <summary>Recovered by a 5-star song.</summary>
        public float FiveStars;
        /// <summary>Recovered when leaving a stop.</summary>
        public float LeaveStop;
        /// <summary>A retry starts with at least this much.</summary>
        public float RetryMinimum;
    }

    [JsonObject(ItemRequired = Required.Always)]
    public class TourStartRules
    {
        public int Retries;
        public int Rerolls;
        public int PerkChoices;
    }

    [JsonObject(ItemRequired = Required.Always)]
    public class TourSongRules
    {
        /// <summary>Songs to choose from at each gig.</summary>
        public int Choices;
        public TourOfferRules Safe = new();
        public TourOfferRules Bold = new();
        /// <summary>Safe songs that can be picked per stop.</summary>
        public int SafePerStop;
        /// <summary>Songs by the same band that can be played in a run.</summary>
        public int PerBand;
        /// <summary>Songs and venues of this many earlier runs are avoided.</summary>
        public int AvoidRuns;
        /// <summary>An objective is only used if this many songs fit it at the rating of every gig of the stop.</summary>
        public int ObjectiveMinimum;
    }

    [JsonObject(ItemRequired = Required.Always)]
    public class TourOfferRules
    {
        /// <summary>The difference with the gig's rating.</summary>
        public int Rating;
        /// <summary>Added to what the song pays.</summary>
        public int Tips;
    }

    [JsonObject(ItemRequired = Required.Always)]
    public class TourTipRules
    {
        public int PerStar;
        /// <summary>The most an objective pays.</summary>
        public int Objective;
    }

    [JsonObject(ItemRequired = Required.Always)]
    public class TourPerkRules
    {
        /// <summary>The most that can be held.</summary>
        public int Limit;
        public int Choices;
        /// <summary>The chance for each perk on offer to be a rare one, 0-1, at the start of a tour.</summary>
        public float RareChance;
        /// <summary>The same at the last stop. It rises evenly in between.</summary>
        public float RareChanceAtEnd;
    }

    [JsonObject(ItemRequired = Required.Always)]
    public class TourShopRules
    {
        /// <summary>The health one purchase recovers.</summary>
        public float Health;
        public int HealthPrice;
        /// <summary>Perks on show.</summary>
        public int PerkChoices;
        public int PerkPrice;
        public int RarePerkPrice;
        public int PerkLimit;
        public int RerollPrice;
        public int RerollLimit;
        public int RetryPrice;
        public int RetryLimit;
    }

    [JsonObject(ItemRequired = Required.Always)]
    public class TourMedal
    {
        public string Id;
        public string Name;
        /// <summary>Tips needed for each gig of the tour.</summary>
        public float TipsPerGig;
        /// <summary>Fans for each gig of the tour, the first time.</summary>
        public int FansPerGig;
    }

    [JsonObject(ItemRequired = Required.Always)]
    public class TourFanRules
    {
        public int PerTip;
        /// <summary>For each gig of the tour, the first time it is finished.</summary>
        public int FinishPerGig;
    }

    [JsonObject(ItemRequired = Required.Always)]
    public class TourUpgrade
    {
        public string Id;
        public string Name;
        public string Text;
        public int    Levels;
        /// <summary>What each level adds.</summary>
        public List<TourEffect> Effects = new();
    }

    public class TourPerk
    {
        [JsonProperty(Required = Required.Always)]
        public string Id;
        [JsonProperty(Required = Required.Always)]
        public string Name;
        [JsonProperty(Required = Required.Always)]
        public string Text;
        /// <summary>The group that a goal can ask for.</summary>
        public const string STAR_POWER = "Star power";

        /// <summary>"Star power", "Health" or "Tips and choice".</summary>
        [JsonProperty(Required = Required.Always)]
        public string Group;
        public bool   Rare;
        [JsonProperty(Required = Required.Always)]
        public List<TourEffect> Effects = new();
    }

    [JsonObject(ItemRequired = Required.Always)]
    public class TourTwist
    {
        public string Id;
        public string Name;
        public string Text;
        /// <summary>Extra tips for each gig at the stop.</summary>
        public int    Tips;
        public List<TourEffect> Effects = new();

        public bool Has(TourEffectType type) => Effects.Any(effect => effect.Type == type);
    }

    /// <summary>What an objective looks at. The result is a percentage, except for <see cref="Overstrums"/>.</summary>
    public enum TourMeasure
    {
        /// <summary>Star power activations, out of the most possible.</summary>
        Activations,
        /// <summary>Activations with a full bar, out of the most possible.</summary>
        FullActivations,
        /// <summary>Activations at the highest multiplier, out of the most possible.</summary>
        MultiplierActivations,
        /// <summary>Notes hit during star power, out of what the star power earned allows.</summary>
        StarPowerNotes,
        /// <summary>Time in star power, out of the most possible.</summary>
        StarPowerTime,
        /// <summary>Notes inside streaks of <see cref="TourObjective.Notes"/> or more.</summary>
        StreakNotes,
        /// <summary>Sections played with <see cref="TourObjective.Accuracy"/> or better.</summary>
        Sections,
        /// <summary>The same for about one in <see cref="TourObjective.Every"/> sections, which light up.</summary>
        MarkedSections,
        /// <summary>Notes hit in guitar solos.</summary>
        SoloNotes,
        /// <summary>Notes hit in the busiest <see cref="TourObjective.Seconds"/> of the song.</summary>
        BusiestNotes,
        /// <summary>Notes hit in the last part of the song, <see cref="TourObjective.Part"/> of its length.</summary>
        LastNotes,
        /// <summary>Broken streaks that are followed by <see cref="TourObjective.Notes"/> clean notes.</summary>
        Comebacks,
        /// <summary>Length of long notes that is held.</summary>
        LongNotes,
        /// <summary>Overstrums per 100 notes. Fewer is better.</summary>
        Overstrums,
    }

    public class TourObjective
    {
        [JsonProperty(Required = Required.Always)]
        public string      Id;
        [JsonProperty(Required = Required.Always)]
        public string      Name;
        [JsonProperty(Required = Required.Always)]
        public string      Text;
        [JsonProperty(Required = Required.Always)]
        public TourMeasure Measure;
        /// <summary>The result that just pays nothing.</summary>
        [JsonProperty(Required = Required.Always)]
        public float ZeroAt;
        /// <summary>The result that pays everything. Lower than <see cref="ZeroAt"/> if less is better.</summary>
        [JsonProperty(Required = Required.Always)]
        public float FullAt;
        /// <summary>Can't be used without star power.</summary>
        public bool StarPower;

        // Details of the measure, where it needs them
        public int?   Notes;
        public float? Accuracy;
        public float? Seconds;
        public float? Part;
        public int?   Every;

        // The songs that fit. Unset ones don't apply.
        public int? MinStarPowerPhrases;
        public int? MinSoloNotes;
        public int? MinLongNotes;
        public int? MinSections;

        /// <summary>
        /// What to multiply the targets by to make them ask for <paramref name="share"/> of what they do. Where less is
        /// better, an easier target is a higher one.
        /// </summary>
        public float GetTargetMultiplier(float share) => FullAt < ZeroAt ? 2 - share : share;

        public bool Fits(TourSong song) =>
            song.StarPowerPhrases >= (MinStarPowerPhrases ?? 0) &&
            song.SoloNotes >= (MinSoloNotes ?? 0) &&
            song.LongNotes >= (MinLongNotes ?? 0) &&
            song.Sections >= (MinSections ?? 0);
    }

    /// <summary>tours/*.json: one tour.</summary>
    public class TourDefinition
    {
        [JsonProperty(Required = Required.Always)]
        public string Id;
        [JsonProperty(Required = Required.Always)]
        public string Name;
        [JsonProperty(Required = Required.Always)]
        public string Text;
        /// <summary>The heading in the list of tours that it is under; null for the first ones.</summary>
        public string Group;
        /// <summary>The place in the list of tours.</summary>
        [JsonProperty(Required = Required.Always)]
        public int    Order;
        /// <summary>The rank that opens it.</summary>
        [JsonProperty(Required = Required.Always)]
        public int    Rank;
        /// <summary>The ids of the tours that have to be finished to open it.</summary>
        [JsonIgnore]
        public List<string> After = new();
        // One id or a list of them. Without a getter it isn't saved with runs, which don't need it
        [JsonProperty("after")]
        private JToken AfterInFile
        {
            set => After = value is JArray ? value.Select(id => id.ToString()).ToList() : new List<string> { value.ToString() };
        }
        /// <summary>Health lost for each 1% of a song's notes that is missed.</summary>
        [JsonProperty(Required = Required.Always)]
        public float  Damage;
        /// <summary>The number of stops with a twist.</summary>
        [JsonProperty(Required = Required.Always)]
        public int    Twists;
        /// <summary>The songs are played in the order of the song list, without a choice.</summary>
        public bool   FixedSongs;
        [JsonProperty(Required = Required.Always)]
        public List<TourStop> Stops = new();

        /// <summary>The tips needed for each medal, instead of those worked out from the rules.</summary>
        public List<int> MedalTips;
        /// <summary>The ids of the objectives and twists that can appear; all of them if left out.</summary>
        public List<string> Objectives;
        public List<string> TwistPool;

        // Only for make_song_lists.py: the challenge themes and games to take songs from, or the songs of a fixed setlist
        public List<string> SongThemes;
        public List<string> SongGames;
        public List<string> Setlist;

        [JsonIgnore]
        public int GigCount => Stops.Sum(stop => stop.Gigs.Count);
        /// <summary>From songs/*.json.</summary>
        [JsonIgnore]
        public List<TourSong> Songs = new();

        /// <summary>The tips needed for the medal at <paramref name="index"/> in the rules.</summary>
        public int GetMedalTips(TourRules rules, int index) => MedalTips != null
            ? MedalTips[index]
            : (int) System.Math.Ceiling(rules.Medals[index].TipsPerGig * GigCount);
    }

    [JsonObject(ItemRequired = Required.Always)]
    public class TourStop
    {
        public string Name;
        /// <summary>The rating of each gig, 0-6.</summary>
        public List<int> Gigs = new();
        /// <summary>File names in Content/venues, without "_Band" and version.</summary>
        public List<string> Venues = new();
        /// <summary>The id of the objective; null for a different one each run.</summary>
        [JsonProperty(Required = Required.Default)]
        public string Objective;
        /// <summary>
        /// The set lists to choose from here, as in Rock Band. The chosen one decides how many gigs there are. It takes the ratings of
        /// <see cref="Gigs"/>, and the last of them for all gigs after those.
        /// </summary>
        [JsonProperty(Required = Required.Default)]
        public List<TourSet> Sets = new();
    }

    public class TourSet
    {
        /// <summary>A gig where the player picks a song as usual.</summary>
        public const string CHOICE = "choice";
        /// <summary>A gig with one song that is drawn.</summary>
        public const string RANDOM = "random";

        [JsonProperty(Required = Required.Always)]
        public string Name;
        /// <summary>One for each gig: <see cref="CHOICE"/>, <see cref="RANDOM"/> or "artist - title".</summary>
        [JsonProperty(Required = Required.Always)]
        public List<string> Songs = new();
        /// <summary>Where it is played; null for one of the venues of the stop.</summary>
        public string Venue;
        /// <summary>Added to what every gig pays.</summary>
        public int Tips;
    }

    /// <summary>One song that fits a tour, made by Tools/tour/make_song_lists.py.</summary>
    public class TourSong
    {
        /// <summary>Path inside the song folder, with forward slashes. Runs refer to it.</summary>
        [JsonProperty(Required = Required.Always)]
        public string Path;

        // Together these identify one version of a song, for when it isn't at that path.
        [JsonProperty(Required = Required.Always)]
        public string Artist;
        [JsonProperty(Required = Required.Always)]
        public string Title;
        public string Charter;
        public string Source;

        /// <summary>The same for every spelling of a band's name.</summary>
        [JsonProperty(Required = Required.Always)]
        public string Band;
        public int    Year;
        /// <summary>The guitar rating, 0-6.</summary>
        [JsonProperty(Required = Required.Always)]
        public int    Rating;
        /// <summary>Well known, so it can be the headliner.</summary>
        public bool   Famous;

        // On Hard guitar
        public int StarPowerPhrases;
        public int SoloNotes;
        public int LongNotes;
        public int Sections;

        /// <summary>How a <see cref="TourSet"/> refers to it, without who made a cover. Null when none does.</summary>
        public string Name;

        /// <summary>The matching song in the library; null if it is missing.</summary>
        [JsonIgnore]
        public SongEntry Entry;
    }

    /// <summary>What a goal adds up or looks for.</summary>
    public enum TourGoalMeasure
    {
        /// <summary>Gigs that meet the conditions.</summary>
        Gigs,
        /// <summary>Different venues played.</summary>
        Venues,
        Notes,
        /// <summary>Hammer-ons and pull-offs hit.</summary>
        HammerOns,
        Activations,
        ActivationsInSong,
        /// <summary>The longest time in star power without a break.</summary>
        StarPowerSeconds,
        /// <summary>Notes in a row in a song.</summary>
        Streak,
        /// <summary>Guitar solos with at least <see cref="TourGoal.Accuracy"/>.</summary>
        Solos,
        /// <summary>Different objectives with full tips.</summary>
        FullObjectives,
        /// <summary>Stops where every gig got full objective tips.</summary>
        FullStops,
        /// <summary>Finished runs that meet the conditions.</summary>
        Runs,
    }

    public class TourGoal
    {
        [JsonProperty(Required = Required.Always)]
        public string Id;
        [JsonProperty(Required = Required.Always)]
        public string Group;
        /// <summary>"{0}" is replaced by the target of the step.</summary>
        [JsonProperty(Required = Required.Always)]
        public string Text;
        [JsonProperty(Required = Required.Always)]
        public TourGoalMeasure Measure;
        [JsonProperty(Required = Required.Always)]
        public List<TourGoalStep> Steps = new();

        // Conditions for each gig that counts
        public int?   Stars;
        /// <summary>0-100.</summary>
        public float? Accuracy;
        public int?   Rating;
        public bool   Bold;
        public bool   FullObjective;

        // Conditions for each run that counts
        public bool   NoRetries;
        public float? HealthBelow;
        /// <summary>The stars every gig of the run needs.</summary>
        public int?   StarsEveryGig;
        /// <summary>Perks of the group "Star power" held at the end.</summary>
        public int?   StarPowerPerks;
        public bool   NoPurchases;
        /// <summary>The run has to be of this tour.</summary>
        public string Tour;
    }

    [JsonObject(ItemRequired = Required.Always)]
    public class TourGoalStep
    {
        public int Target;
        public int Fans;
    }
}
