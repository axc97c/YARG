using System.Collections.Generic;

namespace YARG.Tour
{
    /// <summary>How a song was played, measured during the song.</summary>
    public class TourSongStats
    {
        public int   Stars;
        /// <summary>0-100.</summary>
        public float Percent;
        public int   Score;
        public int   Notes;
        public int   HammerOns;
        public int   Activations;
        public float StarPowerSeconds;
        public int   BestStreak;
        /// <summary>The percentage of each guitar solo, 0-100.</summary>
        public List<float> Solos = new();
        public bool  FullCrowdMeter;

        /// <summary>How well the objective was done: 0 pays nothing, 1 pays everything.</summary>
        public float Objective;

        public float Health;
        public float LowestHealth;
        public bool  Revived;
        /// <summary>Unused star power at the end, as a part of the bar.</summary>
        public float StarPowerLeft;
    }

    /// <summary>A finished gig: what was played, how it went and what it paid.</summary>
    public class TourGigResult
    {
        public int    Stop;
        public string Path;
        public string Title;
        public string Artist;
        public string Band;
        public int    Rating;
        public TourOfferKind Offer;
        public string Venue;
        public string Objective;

        public TourSongStats Stats;

        // Tips
        public int StarTips;
        public int ObjectiveTips;
        /// <summary>For a Safe or Bold song.</summary>
        public int OfferTips;
        public int PerkTips;
        public int TwistTips;
        public int Tips;

        public float HealthBefore;
        /// <summary>Including what the result gave back.</summary>
        public float HealthAfter;

        public bool FullObjective => Stats.Objective >= 1;
    }
}
