using System.Collections.Generic;
using System.Linq;
using YARG.Tour;

namespace YARG.Achievements
{
    /// <summary>Reads what achievements need to know from the runs of a tour.</summary>
    public static class TourRunReader
    {
        public static TourResult GetResult(TourRun run) => new()
        {
            TourId = run.Tour.Id,
            Name = run.Tour.Name,
            Difficulty = run.Difficulty,
            Finished = run.Finished,
            // From lowest to highest, and -1 without one
            Medals = run.Rules.Medals.Select(medal => medal.Id)
                .Take(run.Rules.Medals.FindIndex(medal => medal.Id == run.Medal) + 1).ToList(),
            NoUpgrades = run.UpgradeEffects.Count == 0,
            AlwaysBold = !run.PassedBold && run.Gigs.Any(gig => gig.Offer == TourOfferKind.Bold),
            // Giving up between songs isn't losing
            LostAtEnd = run.Phase == TourPhase.Ended && !run.Finished && run.IsHeadliner && run.Playing != null,
            Twists = run.Gigs.Select(gig => run.GetTwist(gig.Stop)?.Id).Where(id => id != null).Distinct().ToList(),
            Perks = run.HeldPerks.Concat(run.GivenUpPerks).Distinct().ToList(),
        };

        /// <summary>The rank after all runs that have ended, newest first.</summary>
        public static int GetRank(TourProfile profile, IReadOnlyList<TourRun> ended) =>
            // The Tour files may not have been read yet, but every run keeps a copy of the rules
            new TourCareer(new TourConfig { Rules = ended[0].Rules }, profile, ended).Rank;
    }
}
