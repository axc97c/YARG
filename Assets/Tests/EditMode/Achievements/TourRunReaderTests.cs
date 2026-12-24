using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using YARG.Achievements;
using YARG.Tour;
using static YARG.Tour.Tests.TourTestFiles;

namespace YARG.Tests.EditMode.Achievements
{
    /// <summary>Reads real runs, played with the real Tour rules.</summary>
    public class TourRunReaderTests
    {
        private static TourResult Read(TourRun run) => TourRunReader.GetResult(TourRun.Load(run.Save()));

        private static void PlayAll(TourRun run, Func<TourOffer, bool> choose, Func<TourRun, bool> stop = null)
        {
            while (run.Phase != TourPhase.Ended && stop?.Invoke(run) != true)
            {
                if (run.Phase == TourPhase.Stop)
                {
                    run.EnterStop();
                }

                if (run.Phase == TourPhase.Songs)
                {
                    run.StartSong(Math.Max(0, run.Offers.FindIndex(offer => choose(offer))));
                    run.FinishSong(CreateStats(run, 6, 1));
                }
                else if (run.Phase == TourPhase.Shop)
                {
                    run.LeaveShop();
                }
                else
                {
                    run.TakePerk(run.PerkOffers[0], run.PerksFull ? run.HeldPerks[0] : null);
                }
            }
        }

        [Test]
        public void ReadsAFinishedTour()
        {
            var run = CreateRun("world-tour");
            PlayAll(run, _ => true);
            run.Medal = "silver";
            var result = Read(run);

            Assert.That((result.TourId, result.Name, result.Finished, result.LostAtEnd), Is.EqualTo(("world-tour", "World Tour", true, false)));
            Assert.That(result.Medals, Is.EqualTo(new[] { "bronze", "silver" }));
            Assert.That(result.Twists, Is.EquivalentTo(run.Twists.Select(twist => twist.Id)));
            Assert.That(result.NoUpgrades, Is.True);
        }

        [Test]
        public void WithoutAMedalThereIsNone()
        {
            var run = CreateRun("garage-days");
            Assert.That(Read(run).Medals, Is.Empty);
        }

        [Test]
        public void KnowsWhenUpgradesWereUsed() => Assert.That(Read(CreateRun(upgrades: new[]
        {
            new TourEffect { Type = TourEffectType.StartTips, Value = 5 },
        })).NoUpgrades, Is.False);

        [Test]
        public void BoldHasToBePickedEveryTime([Range(1, 8)] int seed)
        {
            // Over this many seeds a gig without any Bold song comes up as well
            var run = CreateRun("world-tour", seed);
            PlayAll(run, offer => offer.Kind == TourOfferKind.Bold);
            Assert.That(Read(run).AlwaysBold, Is.True);

            run = CreateRun("world-tour", seed);
            PlayAll(run, offer => offer.Kind == (run.Gigs.Count == 0 ? TourOfferKind.Standard : TourOfferKind.Bold));
            Assert.That(Read(run).AlwaysBold, Is.False);
        }

        [Test]
        public void AFixedSetlistHasNoBoldSongs()
        {
            var run = CreateRun("hall-of-fame");
            PlayAll(run, _ => true);
            Assert.That(Read(run).AlwaysBold, Is.False);
        }

        [Test]
        public void PerksThatWereReplacedCountToo()
        {
            var run = CreateRun("world-tour");
            PlayAll(run, _ => true);
            Assert.That(run.GivenUpPerks, Is.Not.Empty);
            Assert.That(Read(run).Perks, Is.EquivalentTo(run.HeldPerks.Concat(run.GivenUpPerks).Distinct()));
        }

        [Test]
        public void ARunIsOnlyLostAtTheEndByFailingTheLastGig()
        {
            var run = CreateRun("garage-days");
            PlayAll(run, _ => true, current => current.IsHeadliner && current.Phase == TourPhase.Songs);
            string before = run.Save();
            run.GiveUp();
            Assert.That(Read(run).LostAtEnd, Is.False, "given up before the song");

            run = TourRun.Load(before);
            run.Attach(CreateSongs(), Array.Empty<TourRun>(), new Random(1));
            run.Retries = 0;
            run.StartSong(0);
            run.FailSong(0, false);
            Assert.That(Read(run).LostAtEnd, Is.True);

            run = CreateRun("garage-days");
            PlayAll(run, _ => true, current => current.Phase == TourPhase.Songs);
            run.Retries = 0;
            run.StartSong(0);
            run.FailSong(0, false);
            Assert.That(Read(run).LostAtEnd, Is.False, "the first gig");
        }

        [Test]
        public void TheRankComesFromAllFans()
        {
            var run = CreateRun("garage-days");
            var profile = new TourProfile();
            Assert.That(TourRunReader.GetRank(profile, new[] { run }), Is.EqualTo(0));
            run.Fans.Tips = Config.Rules.Ranks[0];
            Assert.That(TourRunReader.GetRank(profile, new[] { run }), Is.EqualTo(1));
            profile.Goals["goal"] = new List<int> { Config.Rules.Ranks[3] };
            Assert.That(TourRunReader.GetRank(profile, new[] { run }), Is.EqualTo(4));
        }
    }
}
