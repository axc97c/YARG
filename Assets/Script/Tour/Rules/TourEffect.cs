using Newtonsoft.Json;

namespace YARG.Tour
{
    /// <summary>
    /// What a perk, twist or upgrade can change. Values are named in the config files, so they must not be renamed.
    /// "Share" values are fractions: 0.4 is 40% more, -0.25 is 25% less. Several of the same kind multiply.
    /// </summary>
    public enum TourEffectType
    {
        // For the whole run
        /// <summary>Points added to the maximum health, also filled at the start.</summary>
        MaxHealth,
        /// <summary>Extra health recovered when leaving a stop.</summary>
        StopRecovery,
        /// <summary>Extra retries at the start.</summary>
        Retries,
        /// <summary>Extra rerolls at the start.</summary>
        Rerolls,
        /// <summary>Tips to spend at the start, which don't count as earned.</summary>
        StartTips,
        /// <summary>More perks to choose from at the start.</summary>
        StartPerkChoices,
        /// <summary>More perks on show in the shop.</summary>
        ShopPerkChoices,
        /// <summary>Times per stop that the perks on offer can be swapped.</summary>
        PerkSwaps,
        /// <summary>Free rerolls at each stop. They don't add up when unused.</summary>
        StopRerolls,
        /// <summary>Share: shop prices.</summary>
        ShopPrices,

        // Song choice
        /// <summary>More songs to choose from.</summary>
        SongChoices,
        /// <summary>Only this many songs on offer, whatever else applies.</summary>
        OnlySongChoices,
        /// <summary>Rerolls can't be used.</summary>
        NoRerolls,
        /// <summary>Song cards only show the artist.</summary>
        HideSongs,

        // Tips
        /// <summary>Tips for each song that meets the conditions.</summary>
        SongTips,
        /// <summary>Share: the bonus of a Bold song.</summary>
        BoldTips,
        /// <summary>Share: tips for the objective.</summary>
        ObjectiveTips,
        /// <summary>Share: how much an objective asks for. Negative is easier.</summary>
        ObjectiveTargets,

        // Health
        /// <summary>Share: health lost by misses.</summary>
        Damage,
        /// <summary>The first misses of each song that cost no health.</summary>
        FreeMisses,
        /// <summary>Misses during star power cost no health.</summary>
        SafeStarPower,
        /// <summary>Health for every <see cref="TourEffect.Streak"/> notes in a row.</summary>
        StreakHealth,
        /// <summary>Health for activating star power with a full bar.</summary>
        FullActivationHealth,
        /// <summary>Health after each song that meets the conditions.</summary>
        SongHealth,
        /// <summary>Once per run, empty health becomes this instead.</summary>
        Revive,

        // Star power
        /// <summary>Part of the star power bar that is filled at the start of a song.</summary>
        StartStarPower,
        /// <summary>Share: star power from phrases.</summary>
        StarPowerGain,
        /// <summary>Share: how fast star power drains.</summary>
        StarPowerDrain,
        /// <summary>Unused star power carries over to the next song.</summary>
        KeepStarPower,
        NoStarPower,

        // Other changes to a song
        /// <summary>Where the crowd meter starts, 0-1.</summary>
        CrowdMeterStart,
        /// <summary>Share: how fast the crowd meter drops.</summary>
        CrowdMeterDrop,
        /// <summary>Share: song speed.</summary>
        SongSpeed,
        /// <summary>No health bar, crowd meter, score or streak on screen.</summary>
        HideHud,
        /// <summary>Perks don't work at the stop. Only for twists.</summary>
        DisablePerks,
    }

    /// <summary>One change made by a perk, twist or upgrade.</summary>
    public class TourEffect
    {
        [JsonProperty(Required = Required.Always)]
        public TourEffectType Type;
        /// <summary>The size of the effect. Not used by those that are simply on.</summary>
        public float Value;

        // Conditions for SongTips and SongHealth. Unset ones don't apply.
        public int?  MinStars;
        public int?  MinActivations;
        /// <summary>The song has to end with a full crowd meter.</summary>
        public bool  FullCrowdMeter;

        /// <summary>For <see cref="TourEffectType.StreakHealth"/>: the notes in a row it takes.</summary>
        public int?  Streak;
    }
}
