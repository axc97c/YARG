using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using YARG.Core;
using static YARG.Tour.Tests.TourTestFiles;

namespace YARG.Tour.Tests
{
    public class TourRunTests
    {
        private static TourEffect[] Effects(TourEffectType type, float value) =>
            new[] { new TourEffect { Type = type, Value = value } };

        #region The course of a run

        [Test]
        public void ARunGoesThroughAllSteps()
        {
            var run = CreateRun("garage-days");
            Assert.That(run.Phase, Is.EqualTo(TourPhase.StartPerk));
            Assert.That(run.PerkOffers, Has.Count.EqualTo(3));
            run.TakePerk(run.PerkOffers[1]);
            Assert.That(run.Phase, Is.EqualTo(TourPhase.Stop));
            Play(run);
            Assert.That(run.Phase, Is.EqualTo(TourPhase.Songs));
            Play(run);
            Assert.That(run.Phase, Is.EqualTo(TourPhase.Perks));
            run.TakePerk(run.PerkOffers[0]);
            Assert.That(run.Phase, Is.EqualTo(TourPhase.Shop));
            run.LeaveShop();
            Assert.That(run.Phase, Is.EqualTo(TourPhase.Stop));
            Assert.That(run.Stop, Is.EqualTo(1));
            Play(run);
            Assert.That(run.IsHeadliner, Is.True);
            Play(run);

            Assert.That(run.Phase, Is.EqualTo(TourPhase.Ended));
            Assert.That(run.Finished, Is.True);
            Assert.That(run.GigsDone, Is.EqualTo(4));
        }

        [Test]
        public void EveryTourCanBePlayedToTheEnd([Range(1, 5)] int seed)
        {
            foreach (var tour in Config.Tours)
            {
                var run = CreateRun(tour.Id, seed);
                PlayUntil(run, TourPhase.Ended);

                Assert.That(run.Finished, Is.True);
                Assert.That(run.Gigs, Has.Count.EqualTo(run.Tour.GigCount), tour.Id);
                Assert.That(run.HeldPerks, Is.Unique);
                Assert.That(run.HeldPerks, Has.Count.LessThanOrEqualTo(6));
                if (tour.Stops.Any(stop => stop.Sets.Count > 0))
                {
                    // Two set lists can have the same song
                    continue;
                }

                Assert.That(run.Gigs.Select(gig => gig.Path), Is.Unique, tour.Id);
                Assert.That(run.Gigs.GroupBy(gig => gig.Band).Max(band => band.Count()), Is.LessThanOrEqualTo(tour.FixedSongs ? 8 : 2));
            }
        }

        [Test]
        public void ASetListDecidesTheGigsOfAStop()
        {
            var run = CreateRun("rb3-local2", perks: new[] { "thick-skin" });
            Assert.That(run.NeedsSet, Is.True);
            Assert.That(run.Objective.Id, Is.EqualTo("clean-sections"));

            var set = run.CurrentStop.Sets.First(other => other.Songs[0].Contains(" - "));
            run.EnterStop(run.CurrentStop.Sets.IndexOf(set));
            foreach (string song in set.Songs)
            {
                Assert.That(run.Offers.Select(offer => run.GetSong(offer).Name), Is.EqualTo(new[] { song }));
                Assert.That(run.CanReroll, Is.False);
                run = TourRun.Load(run.Save());
                run.Attach(Config.Songs["rb3-local2"], Array.Empty<TourRun>(), new Random(1));
                Play(run);
            }

            Assert.That(run.Phase, Is.EqualTo(TourPhase.Perks));
            Assert.That(Config.Tours.First(tour => tour.Id == "rb3-local2").Stops[0].Gigs, Is.EqualTo(new[] { 1, 1 }),
                "The next run starts with the ratings from the file");
        }

        [Test]
        public void ARandomSongPaysMoreAndACustomOneCanBeChosen()
        {
            int Tips(string kind, out int offers)
            {
                var run = CreateRun("rb1-west", perks: new[] { "thick-skin" });
                run.EnterStop(run.CurrentStop.Sets.FindIndex(set => set.Songs[0] == kind));
                offers = run.Offers.Count;
                return run.Offers.First(offer => offer.Kind == TourOfferKind.Standard).Tips;
            }

            Assert.That(Tips(TourSet.RANDOM, out int random), Is.EqualTo(1));
            Assert.That(random, Is.EqualTo(1));
            Assert.That(Tips(TourSet.CHOICE, out int choice), Is.Zero);
            Assert.That(choice, Is.EqualTo(3));
        }

        [Test]
        public void ALongerSetListPlaysAllItsSongsAtItsVenue()
        {
            var set = Config.Tours.First(tour => tour.Id == "rb1-west").Stops[0].Sets.OrderByDescending(other => other.Songs.Count).First();
            var run = CreateRun("rb1-west", perks: new[] { "thick-skin" });
            run.EnterStop(run.CurrentStop.Sets.FindIndex(other => other.Name == set.Name));

            Assert.That(run.CurrentStop.Gigs, Has.Count.EqualTo(set.Songs.Count).And.Count.GreaterThan(3));
            Assert.That(run.Plan.Venue, Is.EqualTo(set.Venue));
        }

        [Test]
        public void ARunSurvivesSavingAtEveryStep()
        {
            var run = CreateRun("west-coast");
            for (int i = 0; i < 100 && run.Phase != TourPhase.Ended; i++)
            {
                string saved = run.Save();
                run = TourRun.Load(saved);
                run.Attach(CreateSongs(), Array.Empty<TourRun>(), new Random(i));
                Assert.That(run.Save(), Is.EqualTo(saved));

                switch (run.Phase)
                {
                    case TourPhase.Stop:
                        run.EnterStop();
                        break;
                    case TourPhase.Songs:
                        Play(run);
                        break;
                    case TourPhase.Shop:
                        run.LeaveShop();
                        break;
                    default:
                        run.TakePerk(run.PerkOffers[0]);
                        break;
                }
            }

            Assert.That(run.Finished, Is.True);
        }

        [Test]
        public void ARunKeepsItsRulesWhenTheFilesChange()
        {
            var run = TourRun.Load(CreateRun("garage-days").Save());

            Assert.That(run.Rules.Health.Start, Is.EqualTo(100));
            Assert.That(run.Tour.Damage, Is.EqualTo(7.5f));
        }

        [Test]
        public void GivingUpEndsTheRunAndKeepsTheTips()
        {
            var run = CreateRun(perks: new[] { "roadie" });
            Play(run);
            run.GiveUp();

            Assert.That(run.Phase, Is.EqualTo(TourPhase.Ended));
            Assert.That(run.Finished, Is.False);
            Assert.That(run.Medal, Is.Null);
            Assert.That(run.TipsEarned, Is.EqualTo(5));
        }

        #endregion

        #region Failing

        [Test]
        public void AFailedSongUsesARetryAndStartsWithAtLeast50()
        {
            var run = CreateRun(perks: new[] { "roadie" });
            run.EnterStop();
            run.Health = 20;
            run.StartSong(0);
            string song = run.Playing.Path;
            run.FailSong(0, false);

            Assert.That(run.Phase, Is.EqualTo(TourPhase.Failed));
            Assert.That(run.Retries, Is.EqualTo(1));
            run.Retry();
            Assert.That(run.Retries, Is.EqualTo(0));
            Assert.That(run.Health, Is.EqualTo(50));
            Assert.That(run.Playing.Path, Is.EqualTo(song));
            Assert.That(run.Gigs, Is.Empty);
            Assert.That(run.TipsEarned, Is.EqualTo(0));

            run.FailSong(12, false);
            Assert.That(run.Phase, Is.EqualTo(TourPhase.Ended));
            Assert.That(run.Finished, Is.False);
        }

        [Test]
        public void ARetryKeepsMoreThan50()
        {
            var run = CreateRun(perks: new[] { "roadie" });
            run.EnterStop();
            run.Health = 80;
            run.StartSong(0);
            run.FailSong(0, false);
            run.Retry();

            Assert.That(run.Health, Is.EqualTo(80));
        }

        [Test]
        public void ASavedRunFromBeforeANewRuleStillLoads()
        {
            string old = CreateRun().Save();
            string without = old.Replace("\"rareChance\":", "\"goneChance\":");
            Assert.That(without, Is.Not.EqualTo(old));

            Assert.That(TourRun.Load(without).Phase, Is.EqualTo(TourPhase.StartPerk));
        }

        [Test]
        public void WhatOpensATourIsNotSavedWithARun()
        {
            // Another copy of the game may still expect one tour instead of a list
            string saved = CreateRun("highway-61").Save();
            Assert.That(saved, Does.Not.Contain("\"after\""));

            string old = saved.Replace("\"id\":\"highway-61\"", "\"id\":\"highway-61\",\"after\":\"world-tour\"");
            Assert.That(old, Is.Not.EqualTo(saved));
            Assert.That(TourRun.Load(old).Tour.After, Is.EqualTo(new[] { "world-tour" }));
        }

        [Test]
        public void ClosingTheGameDuringASongFailsIt()
        {
            var run = CreateRun(perks: new[] { "roadie" });
            run.EnterStop();
            run.StartSong(0);

            run = TourRun.Load(run.Save());
            Assert.That(run.Phase, Is.EqualTo(TourPhase.Failed));
            run.Attach(CreateSongs(), Array.Empty<TourRun>(), new Random());
            Assert.That(run.GetSong(run.Playing), Is.Not.Null);
            run.Retry();

            Assert.That(TourRun.Load(run.Save()).Phase, Is.EqualTo(TourPhase.Ended));
        }

        [Test]
        public void ASongThatIsGoneIsReplaced()
        {
            var run = CreateRun(perks: new[] { "roadie" });
            run.EnterStop();
            run.StartSong(0);
            string gone = run.Playing.Path;

            run = TourRun.Load(run.Save());
            run.Attach(CreateSongs().Where(song => song.Path != gone), Array.Empty<TourRun>(), new Random());

            Assert.That(run.Phase, Is.EqualTo(TourPhase.Songs));
            Assert.That(run.Offers, Has.Count.EqualTo(3));
            Assert.That(run.Retries, Is.EqualTo(1));
        }

        #endregion

        #region Tips, health and medals

        [Test]
        public void ASongPaysForStarsTheObjectiveAndTheOffer()
        {
            var run = CreateRun(perks: new[] { "roadie" });
            var bold = Play(run, CreateStats(run, 4, 0.65f), TourOfferKind.Bold);
            var safe = Play(run, CreateStats(run, 3, 1), TourOfferKind.Safe);

            Assert.That((bold.StarTips, bold.ObjectiveTips, bold.OfferTips, bold.Tips), Is.EqualTo((4, 3, 4, 11)));
            Assert.That((safe.StarTips, safe.ObjectiveTips, safe.OfferTips, safe.Tips), Is.EqualTo((3, 5, -2, 6)));
            Assert.That(run.TipsEarned, Is.EqualTo(17));
            Assert.That(run.Tips, Is.EqualTo(17));
        }

        [TestCase(0f, 0)]
        [TestCase(0.19f, 0)]
        [TestCase(0.2f, 1)]
        [TestCase(0.6f, 3)]
        [TestCase(0.99f, 4)]
        [TestCase(1f, 5)]
        public void ObjectiveTipsRiseEvenly(float result, int tips) =>
            Assert.That(CreateRun().GetObjectiveTips(result), Is.EqualTo(tips));

        [Test]
        public void ASongNeverCostsTips()
        {
            var run = CreateRun(perks: new[] { "roadie" });
            Assert.That(Play(run, CreateStats(run, 0, 0), TourOfferKind.Safe).Tips, Is.EqualTo(0));
        }

        [Test]
        public void FiveStarsAndLeavingAStopGiveHealth()
        {
            var run = CreateRun(perks: new[] { "tip-jar" });
            run.Health = 50;
            Play(run, CreateStats(run, 5));
            Assert.That(run.Health, Is.EqualTo(55));
            Play(run, CreateStats(run, 4));
            Assert.That(run.Health, Is.EqualTo(75));
        }

        [Test]
        public void HealthStopsAtItsMaximum()
        {
            var run = CreateRun(perks: new[] { "tip-jar" }, upgrades: Effects(TourEffectType.MaxHealth, 10));
            Assert.That(run.Health, Is.EqualTo(110));
            Play(run, CreateStats(run, 5));
            Assert.That(run.Health, Is.EqualTo(110));
        }

        [TestCase(Difficulty.Easy, 11.25f)]
        [TestCase(Difficulty.Medium, 9.375f)]
        [TestCase(Difficulty.Hard, 7.5f)]
        [TestCase(Difficulty.Expert, 6f)]
        public void DamageDependsOnTheDifficulty(Difficulty difficulty, float damage) =>
            Assert.That(CreateRun("garage-days", difficulty: difficulty).DamagePerPercent, Is.EqualTo(damage).Within(0.001f));

        // Garage Days has 4 gigs
        [TestCase(23, null)]
        [TestCase(24, "bronze")]
        [TestCase(28, "silver")]
        [TestCase(31, "silver")]
        [TestCase(32, "gold")]
        public void MedalsCountEarnedTips(int tips, string medal)
        {
            var run = CreateRun("garage-days", perks: new[] { "roadie" });
            PlayUntil(run, TourPhase.Ended, run =>
            {
                if (run.IsHeadliner)
                {
                    run.TipsEarned = tips - 5;
                }

                return CreateStats(run, 2, 0.6f);
            });

            Assert.That((run.TipsEarned, run.Medal), Is.EqualTo((tips, medal)));
        }

        [Test]
        public void SpendingDoesNotLowerTheMedal()
        {
            var run = CreateRun(perks: new[] { "roadie" });
            PlayUntil(run, TourPhase.Shop);
            int earned = run.TipsEarned;
            run.Buy(TourShopItem.Reroll);

            Assert.That(run.TipsEarned, Is.EqualTo(earned));
            Assert.That(run.Tips, Is.EqualTo(earned - 4));
        }

        [Test]
        public void ATourCanHaveItsOwnMedals()
        {
            var tour = new TourDefinition { MedalTips = new List<int> { 1, 2, 3 }, Stops = Config.Tours[0].Stops };
            Assert.That(tour.GetMedalTips(Config.Rules, 2), Is.EqualTo(3));
            Assert.That(Config.Tours[0].GetMedalTips(Config.Rules, 2), Is.EqualTo(32));
        }

        #endregion

        #region Songs on offer

        [Test]
        public void ThreeOffersAroundTheRating([Range(1, 10)] int seed)
        {
            var run = CreateRun(seed: seed, perks: new[] { "roadie" });
            run.EnterStop();
            int rating = run.CurrentStop.Gigs[0];

            Assert.That(run.Offers.Select(offer => offer.Kind),
                Is.EqualTo(new[] { TourOfferKind.Safe, TourOfferKind.Standard, TourOfferKind.Bold }));
            Assert.That(run.Offers.Select(offer => run.GetSong(offer).Rating), Is.EqualTo(new[] { rating - 1, rating, rating + 1 }));
            Assert.That(run.Offers.Select(offer => offer.Tips), Is.EqualTo(new[] { -2, 0, 4 }));
        }

        [Test]
        public void OneSafeSongPerStop()
        {
            var run = CreateRun(perks: new[] { "roadie" });
            Play(run, kind: TourOfferKind.Safe);
            Assert.That(run.Offers.Select(offer => offer.Kind),
                Is.EqualTo(new[] { TourOfferKind.Standard, TourOfferKind.Standard, TourOfferKind.Bold }));
            Play(run);
            run.TakePerk(run.PerkOffers[0]);
            run.LeaveShop();
            run.EnterStop();
            Assert.That(run.Offers[0].Kind, Is.EqualTo(TourOfferKind.Safe));
        }

        [Test]
        public void ARerollReplacesAllSongs()
        {
            var run = CreateRun(perks: new[] { "roadie" });
            run.EnterStop();
            var before = run.Offers.Select(offer => offer.Path).ToList();
            run.Reroll();

            Assert.That(run.Offers.Select(offer => offer.Path).Intersect(before), Is.Empty);
            Assert.That(run.RerollsLeft, Is.EqualTo(0));
            Assert.That(run.CanReroll, Is.False);
            Assert.Throws<InvalidOperationException>(run.Reroll);
        }

        [Test]
        public void TheHeadlinerIsWellKnownAndCannotBeRerolled([Range(1, 10)] int seed)
        {
            var run = CreateRun("garage-days", seed, new[] { "roadie" });
            while (!run.IsHeadliner || run.Phase != TourPhase.Songs)
            {
                PlayUntil(run, TourPhase.Shop);
                run.LeaveShop();
                Play(run);
            }

            run.Rerolls = 3;
            Assert.That(run.CanReroll, Is.False);
            Assert.That(run.Offers.Select(offer => offer.Kind),
                Is.EqualTo(new[] { TourOfferKind.Standard, TourOfferKind.Standard, TourOfferKind.Bold }));
            Assert.That(run.Offers.All(offer => run.GetSong(offer).Famous), Is.True);
        }

        [Test]
        public void WithTooFewFittingSongsTheHeadlinerIsStillWellKnown([Range(1, 10)] int seed)
        {
            var songs = CreateSongs();
            // Only three famous songs near the end of the tour fit the objective, each by another band
            songs.ForEach(song => song.SoloNotes = song.Rating >= 1 && (!song.Famous || song.Path.EndsWith($"/{song.Rating * 4}")) ? 50 : 0);
            var run = CreateRun("garage-days", seed, new[] { "roadie" });
            run.Attach(songs, Array.Empty<TourRun>(), new Random(seed));
            run.Objectives = Config.Objectives;
            run.Plans[1].Objective = "solo-spot";
            while (!run.IsHeadliner || run.Phase != TourPhase.Songs)
            {
                PlayUntil(run, TourPhase.Shop);
                run.LeaveShop();
                Play(run);
            }

            Assert.That(run.Offers.All(offer => run.GetSong(offer).Famous), Is.True);
        }

        [Test]
        public void SongsAndVenuesOfTheLastTwoRunsAreAvoided()
        {
            var earlier = new List<TourRun>();
            for (int i = 0; i < 3; i++)
            {
                var run = CreateRun("garage-days", i, earlier: earlier.Take(2).ToList());
                PlayUntil(run, TourPhase.Ended);
                var songs = earlier.Take(2).SelectMany(other => other.Gigs).Select(gig => gig.Path);
                var venues = earlier.Take(2).SelectMany(other => other.Plans).Select(plan => plan.Venue);
                Assert.That(run.Gigs.Select(gig => gig.Path).Intersect(songs), Is.Empty);
                Assert.That(run.Plans.Select(plan => plan.Venue).Intersect(venues), Is.Empty);
                earlier.Insert(0, run);
            }
        }

        [Test]
        public void AChoiceNeverHasTwoSongsByOneArtist([Range(1, 10)] int seed)
        {
            // Most songs are by one band, and nothing is left at some ratings
            var songs = CreateSongs().Where(song => song.Rating != 2).ToList();
            for (int i = 0; i < songs.Count; i++)
            {
                songs[i].Band = i % 8 == 0 ? songs[i].Band : "same";
            }

            var run = CreateRun(seed: seed, perks: new[] { "wide-setlist" });
            run.Rerolls = 100;
            run.Attach(songs, Array.Empty<TourRun>(), new Random(seed));
            PlayUntil(run, TourPhase.Ended, _ =>
            {
                if (run.Phase == TourPhase.Stop)
                {
                    run.EnterStop();
                }

                CheckOffers();
                if (run.CanReroll)
                {
                    run.Reroll();
                    CheckOffers();
                }

                return CreateStats(run);
            });

            Assert.That(run.Finished, Is.True);

            void CheckOffers()
            {
                Assert.That(run.Offers, Is.Not.Empty);
                Assert.That(run.Offers.Select(offer => run.GetSong(offer).Band), Is.Unique);
            }
        }

        [Test]
        public void WithTooFewSongsThereIsStillAChoice()
        {
            // Nothing at the Safe and Bold ratings, and all by one band
            var songs = CreateSongs().Where(song => song.Rating == 1).Take(9).ToList();
            songs.ForEach(song => song.Band = "same");
            var run = CreateRun("garage-days", perks: new[] { "roadie" });
            run.Attach(songs, Array.Empty<TourRun>(), new Random(1));
            PlayUntil(run, TourPhase.Ended);

            Assert.That(run.Finished, Is.True);
            Assert.That(run.Gigs.Select(gig => gig.Path), Is.Unique);
        }

        [Test]
        public void StarPowerObjectivesOnlyOfferSongsWithEnoughPhrases()
        {
            var songs = CreateSongs();
            foreach (var song in songs.Where(song => song.Path.EndsWith("1") || song.Path.EndsWith("2")))
            {
                song.StarPowerPhrases = 3;
            }

            for (int seed = 0; seed < 30; seed++)
            {
                var run = CreateRun(seed: seed, perks: new[] { "roadie" });
                run.Attach(songs, Array.Empty<TourRun>(), new Random(seed));
                run.EnterStop();
                if (run.Objective.StarPower)
                {
                    Assert.That(run.Offers.All(offer => run.GetSong(offer).StarPowerPhrases >= 4), Is.True);
                }
            }
        }

        [Test]
        public void AnObjectiveNeedsTenSongsPerRating()
        {
            var tour = Config.Tours.First(tour => tour.Id == "garage-days");
            var songs = tour.Songs.ToList();
            try
            {
                foreach (var song in tour.Songs.Where(song => song.Rating == 1).Skip(9))
                {
                    song.SoloNotes = 0;
                }

                var first = Enumerable.Range(0, 200).Select(seed => CreateRun("garage-days", seed)).ToList();
                Assert.That(first.Select(run => run.Plans[0].Objective), Has.No.Member("solo-spot"));
                Assert.That(first.Select(run => run.Plans[1].Objective), Has.Member("solo-spot"));
            }
            finally
            {
                tour.Songs.ForEach(song => song.SoloNotes = 50);
            }
        }

        [Test]
        public void TheHallOfFameHasAFixedOrder()
        {
            var run = CreateRun("hall-of-fame");
            run.TakePerk(run.PerkOffers[0]);
            run.EnterStop();
            Assert.That(run.Offers, Has.Count.EqualTo(1));
            Assert.That(run.RerollsAllowed, Is.False);
            PlayUntil(run, TourPhase.Ended);
            Assert.That(run.Gigs.Select(gig => gig.Path), Is.EqualTo(CreateSongs().Take(8).Select(song => song.Path)));
        }

        [Test]
        public void TheHallOfFameNeverRepeatsASong()
        {
            var run = CreateRun("hall-of-fame", perks: new[] { "roadie" });
            run.EnterStop();
            Play(run);
            run = TourRun.Load(run.Save());
            // One of the songs that are already played
            run.Attach(CreateSongs().Take(8).Skip(1), Array.Empty<TourRun>(), new Random());
            PlayUntil(run, TourPhase.Ended);
            Assert.That(run.Gigs.Select(gig => gig.Path), Is.Unique);
        }

        #endregion

        #region Stops and twists

        [Test]
        public void AVenueThatIsNotInstalledIsSkipped()
        {
            for (int seed = 0; seed < 10; seed++)
            {
                var run = CreateRun("garage-days", seed, venues: new[] { "GH3_Party", "Other" });
                Assert.That(run.Plans.Select(plan => plan.Venue), Is.EqualTo(new[] { "GH3_Party", run.Plans[1].Venue }));
                Assert.That(run.Plans[1].Venue, Is.EqualTo("Other").Or.EqualTo("GH3_Party"));
            }

            Assert.That(CreateRun("garage-days", venues: new string[0]).Plans[0].Venue, Is.Null);
        }

        [Test]
        public void TwistsAreNeverAtTheFirstOrLastStop()
        {
            var twists = new HashSet<string>();
            for (int seed = 0; seed < 100; seed++)
            {
                var run = CreateRun("world-tour", seed);
                Assert.That(run.Plans.Count(plan => plan.Twist != null), Is.EqualTo(3));
                Assert.That(run.Plans[0].Twist, Is.Null);
                Assert.That(run.Plans[^1].Twist, Is.Null);
                Assert.That(run.Plans.Select(plan => plan.Objective), Is.Unique);
                for (int stop = 0; stop < run.Plans.Count; stop++)
                {
                    if (run.Plans[stop].Twist == "power-cut")
                    {
                        Assert.That(run.Objectives.First(objective => objective.Id == run.Plans[stop].Objective).StarPower, Is.False);
                    }
                }

                twists.UnionWith(run.Twists.Select(twist => twist.Id));
            }

            Assert.That(twists, Has.Count.EqualTo(8));
        }

        /// <summary>A run at its second stop, which has this twist.</summary>
        private static TourRun CreateRunWithTwist(string twist, params string[] perks)
        {
            var run = CreateRun(perks: perks.Length == 0 ? new[] { "roadie" } : perks);
            PlayUntil(run, TourPhase.Shop);
            run.Twists = Config.Twists;
            run.Plans[1].Twist = twist;
            run.HeldPerks = perks.ToList();
            run.LeaveShop();
            return run;
        }

        [Test]
        public void ATwistPaysTwoMoreTips()
        {
            var run = CreateRunWithTwist("power-cut");
            Assert.That(Play(run).TwistTips, Is.EqualTo(2));
            Assert.That(run.Effects.Has(TourEffectType.NoStarPower), Is.True);
        }

        [Test]
        public void PromotersPickOffersOneSong()
        {
            var run = CreateRunWithTwist("promoters-pick", "wide-setlist");
            run.EnterStop();
            Assert.That(run.Offers.Select(offer => offer.Kind), Is.EqualTo(new[] { TourOfferKind.Standard }));
            Assert.That(run.CanReroll, Is.False);
        }

        [Test]
        public void LostLuggageTurnsPerksOffButNotUpgrades()
        {
            var run = CreateRunWithTwist("lost-luggage", "thick-skin", "tip-jar", "roadie", "inside-contact");
            run.UpgradeEffects = Effects(TourEffectType.Damage, -0.05f).ToList();
            Assert.That(run.DamagePerPercent, Is.EqualTo(7.25f * 0.95f).Within(0.001f));
            Assert.That(run.RerollsLeft, Is.EqualTo(run.Rerolls));
            Assert.That(Play(run).PerkTips, Is.EqualTo(0));

            // Leaving the stop is after it, so Roadie works again
            run.Health = 10;
            Play(run);
            Assert.That(run.Health, Is.EqualTo(40));
        }

        [Test]
        public void PressNightDoublesObjectiveTipsAndHurtsMore()
        {
            var run = CreateRunWithTwist("press-night");
            Assert.That(run.DamagePerPercent, Is.EqualTo(7.25f * 1.25f).Within(0.001f));
            Assert.That(Play(run, CreateStats(run, 4, 0.6f)).ObjectiveTips, Is.EqualTo(6));
        }

        [TestCase("tough-crowd", TourEffectType.CrowdMeterStart, 1.25f)]
        [TestCase("tough-crowd", TourEffectType.CrowdMeterDrop, 2f)]
        [TestCase("running-late", TourEffectType.SongSpeed, 1.05f)]
        public void OtherTwistsReachTheSong(string twist, TourEffectType type, float multiplier) =>
            Assert.That(CreateRunWithTwist(twist).Effects.Multiplier(type), Is.EqualTo(multiplier).Within(0.001f));

        [TestCase("no-soundcheck", TourEffectType.HideSongs)]
        [TestCase("dead-monitors", TourEffectType.HideHud)]
        public void HidingTwistsReachTheScreen(string twist, TourEffectType type) =>
            Assert.That(CreateRunWithTwist(twist).Effects.Has(type), Is.True);

        #endregion

        #region Perks

        [Test]
        public void TheSeventhPerkReplacesOne()
        {
            var six = new[] { "roadie", "tip-jar", "haggler", "thick-skin", "slow-starter", "in-the-zone" };
            var run = CreateRun(perks: six);
            PlayUntil(run, TourPhase.Perks);
            string offer = run.PerkOffers[0];

            Assert.Throws<InvalidOperationException>(() => run.TakePerk(offer));
            Assert.Throws<InvalidOperationException>(() => run.TakePerk(offer, "wide-setlist"));
            run.TakePerk(offer, "haggler");
            Assert.That(run.HeldPerks, Is.EqualTo(six.Except(new[] { "haggler" }).Append(offer)));
        }

        [Test]
        public void WithSixPerksTheOfferCanBeRefused()
        {
            var run = CreateRun(perks: new[] { "roadie" });
            PlayUntil(run, TourPhase.Perks);
            Assert.Throws<InvalidOperationException>(run.SkipPerk);
            run.HeldPerks = Config.Perks.Take(6).Select(perk => perk.Id).ToList();
            run.SkipPerk();
            Assert.That(run.Phase, Is.EqualTo(TourPhase.Shop));
        }

        [Test]
        public void HeldPerksAreNotOfferedAgain()
        {
            for (int seed = 0; seed < 50; seed++)
            {
                var run = CreateRun(seed: seed);
                PlayUntil(run, TourPhase.Shop);
                Assert.That(run.PerkOffers.Intersect(run.HeldPerks), Is.Empty);
            }
        }

        [Test]
        public void RarePerksShowUpMoreOftenLater()
        {
            float Share(string tour, TourPhase phase, int stop) => (float) Enumerable.Range(0, 1500).SelectMany(seed =>
            {
                var run = CreateRun(tour, seed);
                run.Stop = stop;
                run.HeldPerks.Clear();
                run.PerkSwaps = 1;
                run.SwapPerks();
                return run.PerkOffers.Select(run.GetPerk);
            }).Average(perk => perk.Rare ? 1 : 0);

            Assert.That(Share("world-tour", TourPhase.StartPerk, 0), Is.EqualTo(0.1f).Within(0.03f));
            Assert.That(Share("world-tour", TourPhase.StartPerk, 7), Is.EqualTo(0.3f).Within(0.03f));
        }

        [Test]
        public void PerksThatChangeSongChoice()
        {
            var run = CreateRun(perks: new[] { "wide-setlist", "show-off", "inside-contact" });
            Assert.That(run.RerollsLeft, Is.EqualTo(1), "one that was there from the start");
            run.HeldPerks.Remove("roadie");
            PlayUntil(run, TourPhase.Shop);
            run.LeaveShop();
            Assert.That(run.StopRerolls, Is.EqualTo(1));
            run.EnterStop();

            Assert.That(run.Offers.Select(offer => offer.Kind), Is.EqualTo(new[]
                { TourOfferKind.Safe, TourOfferKind.Standard, TourOfferKind.Standard, TourOfferKind.Bold }));
            Assert.That(run.Offers[3].Tips, Is.EqualTo(8));
            run.Reroll();
            Assert.That((run.StopRerolls, run.Rerolls), Is.EqualTo((0, 1)), "the free one goes first");
        }

        [Test]
        public void PerksThatPayTips()
        {
            var run = CreateRun(perks: new[] { "tip-jar", "crowd-surfer" });
            var stats = CreateStats(run, 4);
            stats.Activations = 3;
            Assert.That(Play(run, stats).PerkTips, Is.EqualTo(2));
            stats = CreateStats(run, 3);
            stats.Activations = 2;
            Assert.That(Play(run, stats).PerkTips, Is.EqualTo(0));
        }

        [Test]
        public void PerksThatGiveHealthAfterASong()
        {
            var run = CreateRun(perks: new[] { "standing-ovation", "friendly-crowd", "roadie" });
            run.Health = 10;
            var stats = CreateStats(run, 4);
            stats.FullCrowdMeter = true;
            Play(run, stats);
            Assert.That(run.Health, Is.EqualTo(22));
            Play(run, CreateStats(run, 3));
            Assert.That(run.Health, Is.EqualTo(52), "20 for the stop and 10 for Roadie");
        }

        [Test]
        public void PerksThatChangeStarPowerAtTheStart()
        {
            var run = CreateRun(perks: new[] { "warm-up-act" });
            Assert.That(run.StartStarPower, Is.EqualTo(0.5f));
            var stats = CreateStats(run);
            stats.StarPowerLeft = 0.25f;
            Play(run, stats);
            Assert.That(run.StartStarPower, Is.EqualTo(0.5f), "nothing carries over without the perk");
            run.HeldPerks.Add("encore-energy");
            Assert.That(run.StartStarPower, Is.EqualTo(0.75f));
            run.StarPower = 1;
            Assert.That(run.StartStarPower, Is.EqualTo(1f));
        }

        [Test]
        public void UpgradesCountAtTheStart()
        {
            var upgrades = Config.Rules.Upgrades.SelectMany(upgrade => Enumerable.Repeat(upgrade.Effects, upgrade.Levels))
                .SelectMany(effects => effects).ToList();
            var run = CreateRun("garage-days", upgrades: upgrades);

            Assert.That(run.Health, Is.EqualTo(140));
            Assert.That(run.Retries, Is.EqualTo(3));
            Assert.That(run.Rerolls, Is.EqualTo(3));
            Assert.That((run.Tips, run.TipsEarned), Is.EqualTo((10, 0)));
            Assert.That(run.PerkOffers, Has.Count.EqualTo(5));
            Assert.That(run.DamagePerPercent, Is.EqualTo(7.5f * 0.95f * 0.95f).Within(0.001f));
            Assert.That(run.Effects.Multiplier(TourEffectType.StarPowerGain), Is.EqualTo(1.21f).Within(0.001f));

            var before = run.PerkOffers.ToList();
            run.SwapPerks();
            Assert.That(run.PerkOffers.Intersect(before), Is.Empty);
            Assert.Throws<InvalidOperationException>(run.SwapPerks);

            run.TakePerk(run.PerkOffers.First(perk => perk != "roadie"));
            run.HeldPerks.Clear();
            Play(run);
            run.Health = 50;
            Play(run);
            Assert.That(run.Health, Is.EqualTo(85), "20 for the stop and 15 for Recovery");
            run.TakePerk(run.PerkOffers[0]);
            Assert.That(run.PerkOffers, Has.Count.EqualTo(4));
        }

        #endregion

        #region Shop

        private static TourRun CreateRunInShop(int tips, params string[] perks)
        {
            var run = CreateRun(perks: perks.Length == 0 ? new[] { "roadie" } : perks);
            PlayUntil(run, TourPhase.Shop);
            run.HeldPerks = perks.ToList();
            run.PerkOffers = new List<string> { "slow-burn", "show-off", "big-finish" };
            run.Tips = tips;
            run.Health = 50;
            return run;
        }

        [Test]
        public void TheShopSellsWhatItSays()
        {
            var run = CreateRunInShop(100);
            run.Buy(TourShopItem.Health);
            Assert.That((run.Health, run.Tips), Is.EqualTo((70f, 88)));
            run.Buy(TourShopItem.Health);
            run.Buy(TourShopItem.Health);
            Assert.That((run.Health, run.Tips), Is.EqualTo((100f, 64)));
            Assert.That(run.CanBuy(TourShopItem.Health), Is.False);

            run.Buy(TourShopItem.Perk, "show-off");
            Assert.That(run.Tips, Is.EqualTo(44), "a rare one");
            Assert.That(run.HeldPerks, Is.EqualTo(new[] { "show-off" }));
            Assert.That(run.CanBuy(TourShopItem.Perk, "slow-burn"), Is.False);

            int rerolls = run.Rerolls;
            run.Buy(TourShopItem.Reroll);
            run.Buy(TourShopItem.Reroll);
            Assert.That((run.Rerolls, run.Tips), Is.EqualTo((rerolls + 2, 36)));
            Assert.That(run.CanBuy(TourShopItem.Reroll), Is.False);

            run.Buy(TourShopItem.Retry);
            Assert.That((run.Retries, run.Tips), Is.EqualTo((2, 12)));
            Assert.That(run.CanBuy(TourShopItem.Retry), Is.False);
            Assert.That(run.Shopped, Is.True);
        }

        [Test]
        public void TheLimitsAreForOneVisit()
        {
            var run = CreateRunInShop(8);
            run.Buy(TourShopItem.Reroll);
            run.Buy(TourShopItem.Reroll);
            run.LeaveShop();
            PlayUntil(run, TourPhase.Shop);
            run.Tips = 4;
            Assert.That(run.CanBuy(TourShopItem.Reroll), Is.True);
        }

        [Test]
        public void TooFewTipsBuyNothing()
        {
            var run = CreateRunInShop(11);
            Assert.That(run.CanBuy(TourShopItem.Health), Is.False);
            Assert.Throws<InvalidOperationException>(() => run.Buy(TourShopItem.Health));
            Assert.That(run.Tips, Is.EqualTo(11));
        }

        [Test]
        public void HagglerMakesEverythingCheaper()
        {
            var run = CreateRunInShop(100, "haggler");
            Assert.That(run.GetPrice(TourShopItem.Health), Is.EqualTo(9));
            Assert.That(run.GetPrice(TourShopItem.Perk, "slow-burn"), Is.EqualTo(9));
            Assert.That(run.GetPrice(TourShopItem.Perk, "show-off"), Is.EqualTo(15));
            Assert.That(run.GetPrice(TourShopItem.Reroll), Is.EqualTo(3));
            Assert.That(run.GetPrice(TourShopItem.Retry), Is.EqualTo(18));
        }

        [Test]
        public void AnExtraPerkFromTheShopAlsoReplacesOne()
        {
            var run = CreateRunInShop(100, "roadie", "tip-jar", "haggler", "thick-skin", "slow-starter", "in-the-zone");
            Assert.Throws<InvalidOperationException>(() => run.Buy(TourShopItem.Perk, "slow-burn"));
            Assert.That(run.Tips, Is.EqualTo(100), "a purchase that doesn't work costs nothing");
            run.Buy(TourShopItem.Perk, "slow-burn", "haggler");
            Assert.That(run.HeldPerks, Has.Count.EqualTo(6));
            Assert.That(run.Tips, Is.EqualTo(91), "still with the discount");
        }

        #endregion
    }
}
