using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using YARG.Achievements;
using YARG.Core;

namespace YARG.Tests.EditMode.Achievements
{
    public class AchievementEvaluatorTests
    {
        private static readonly Guid Alex = Guid.NewGuid();
        private static readonly Guid Sam = Guid.NewGuid();

        private AchievementHistory _history;
        private int _day;

        [SetUp]
        public void SetUp()
        {
            _history = new AchievementHistory();
            _day = 0;
        }

        /// <summary>Adds a play by Alex on guitar and Medium with 3 stars, a day after the one before.</summary>
        private AchievementPlay Play(string artist = "Queen", string title = "Bohemian Rhapsody", Action<AchievementPlay> change = null)
        {
            _day++;
            return AddTo(artist, title, change);
        }

        private AchievementPlay AddTo(string artist, string title, Action<AchievementPlay> change)
        {
            var play = new AchievementPlay
            {
                Date = GetDate(_day), Counts = true, PlayerId = Alex, PlayerName = "Alex", Artist = artist, Title = title,
                Instrument = Instrument.FiveFretGuitar, Difficulty = Difficulty.Medium, Stars = 3, Players = 1, Speed = 100,
            };
            change?.Invoke(play);
            _history.Add(play);
            return play;
        }

        private static DateTime GetDate(int day) => new DateTime(2026, 1, 1).AddDays(day);

        private RuleProgress Get(AchievementRule rule) => new AchievementEvaluator(_history).GetProgress(rule);

        private double Count(AchievementRule rule)
        {
            rule.Target ??= 1;
            return Get(rule).Value;
        }

        [Test]
        public void CountsASongOnceWhoeverPlaysItAndWhicheverVersion()
        {
            Play("The Offspring", "Self Esteem");
            Play("Offspring", "Self-Esteem", play => play.PlayerId = Sam);
            Play("Alice Cooper (WaveGroup)", "School’s Out");
            Play("Alice Cooper", "School's Out");

            Assert.That(Count(new AchievementRule { Count = AchievementCount.Songs }), Is.EqualTo(2));
            Assert.That(Count(new AchievementRule { Count = AchievementCount.Plays }), Is.EqualTo(4));
        }

        [Test]
        public void IgnoresPlaysThatDontCount()
        {
            Play(change: play => play.Counts = false);
            Assert.That(Count(new AchievementRule { Count = AchievementCount.Plays }), Is.Zero);
        }

        [Test]
        public void FailedSongsOnlyCountWhereAskedFor()
        {
            Play();
            Play(change: play => { play.Failed = true; play.Progress = 93; });
            Play(change: play => { play.Failed = true; play.Progress = 50; });

            Assert.That(Count(new AchievementRule { Count = AchievementCount.Plays }), Is.EqualTo(1));
            Assert.That(Count(new AchievementRule
            {
                Count = AchievementCount.Plays, Failed = true, Min = new() { ["progress"] = 90 },
            }), Is.EqualTo(1));
        }

        [Test]
        public void AHigherDifficultyCountsForLowerOnes()
        {
            Play(title: "One", change: play => play.Difficulty = Difficulty.Expert);
            Play(title: "Two", change: play => play.Difficulty = Difficulty.Hard);
            Play(title: "Three");

            Assert.That(Count(new AchievementRule { Count = AchievementCount.Songs }), Is.EqualTo(3));
            Assert.That(Count(new AchievementRule { Count = AchievementCount.Songs, Difficulty = Difficulty.Hard }), Is.EqualTo(2));
            Assert.That(Count(new AchievementRule { Count = AchievementCount.Songs, Difficulty = Difficulty.Expert }), Is.EqualTo(1));
        }

        [Test]
        public void AppliesTheFiltersOfAPlay()
        {
            Play(change: play =>
            {
                play.Stars = 4;
                play.Accuracy = 94.99999; // from a fraction
                play.Speed = 110;
                play.Minutes = 5.9;
                play.Rating = 6;
                play.Year = 1975;
                play.Game = "Rock Band 3";
                play.Genre = "Classic Rock";
            });

            void Check(bool fits, AchievementRule rule) =>
                Assert.That(Count(rule), Is.EqualTo(fits ? 1 : 0), Newtonsoft.Json.JsonConvert.SerializeObject(rule));

            Check(true, new AchievementRule { Stars = 4 });
            Check(false, new AchievementRule { Stars = 5 });
            Check(true, new AchievementRule { Accuracy = 95 });
            Check(false, new AchievementRule { Accuracy = 96 });
            Check(true, new AchievementRule { Speed = 110 });
            Check(false, new AchievementRule { Speed = 115 });
            Check(false, new AchievementRule { Minutes = 6 });
            Check(true, new AchievementRule { Rating = 6 });
            Check(true, new AchievementRule { Decades = new() { 1960, 1970 } });
            Check(false, new AchievementRule { Decades = new() { 1980 } });
            Check(true, new AchievementRule { Games = new() { "Rock Band 3" } });
            Check(false, new AchievementRule { Games = new() { "Rock Band 2" } });
            Check(true, new AchievementRule { Genres = new() { "classic rock" } });
            Check(true, new AchievementRule { Artists = new() { "Someone", "The Queen|Queen" } });
            Check(false, new AchievementRule { Artists = new() { "Queens" } });
            Check(true, new AchievementRule { Songs = new() { "Bohemian Rhapsody" } });
            Check(true, new AchievementRule { Instruments = new() { "guitar" } });
            Check(false, new AchievementRule { Instruments = new() { "bass", "rhythm" } });
            Check(true, new AchievementRule { Max = new() { ["players"] = 1 } });
            Check(false, new AchievementRule { Min = new() { ["players"] = 2 } });
        }

        [Test]
        public void AnUnknownDetailNeverFitsAFilter()
        {
            Play();
            Assert.That(Count(new AchievementRule { Max = new() { ["starPowerUses"] = 0 } }), Is.Zero);
            Assert.That(Count(new AchievementRule { Min = new() { ["starPowerUses"] = 0 } }), Is.Zero);
            Assert.That(Count(new AchievementRule { Decades = new List<int> { 1970 } }), Is.Zero);
        }

        [Test]
        public void ListsWhatIsMissing()
        {
            Play("Metallica", "One");
            Play("Metallica", "Battery");
            Play("Slayer", "Raining Blood");
            Play("Queen");

            var progress = Get(new AchievementRule
            {
                Count = AchievementCount.Artists, Target = 4,
                Artists = new() { "Metallica", "Megadeth", "Slayer", "Anthrax|Anthraxx" },
            });
            Assert.That(progress.Value, Is.EqualTo(2));
            Assert.That(progress.IsReached, Is.False);
            Assert.That(progress.Done, Is.EqualTo(new[] { "Metallica", "Slayer" }));
            Assert.That(progress.Missing, Is.EqualTo(new[] { "Megadeth", "Anthrax" }));
        }

        [Test]
        public void CountsDecadesGamesGenresAlbumsAndVenues()
        {
            Play(title: "One", change: play => { play.Year = 1969; play.Game = "A"; play.Genre = "Rock"; play.Venue = "V1"; });
            Play(title: "Two", change: play => { play.Year = 1961; play.Game = "B"; play.Genre = "rock"; play.Venue = "V2"; });
            Play(title: "Three", change: play => { play.Year = 1970; play.FinishedAlbum = "Ride the Lightning"; });

            Assert.That(Count(new AchievementRule { Count = AchievementCount.Decades }), Is.EqualTo(2));
            Assert.That(Count(new AchievementRule { Count = AchievementCount.Games }), Is.EqualTo(2));
            Assert.That(Count(new AchievementRule { Count = AchievementCount.Genres }), Is.EqualTo(1));
            Assert.That(Count(new AchievementRule { Count = AchievementCount.Venues }), Is.EqualTo(2));
            Assert.That(Count(new AchievementRule { Count = AchievementCount.Albums }), Is.EqualTo(1));
            Assert.That(Get(new AchievementRule { Count = AchievementCount.Decades, Decades = new() { 1960, 1970, 1980 }, Target = 3 })
                .Missing, Is.EqualTo(new[] { "1980s" }));
        }

        [Test]
        public void AddsUpAndTakesTheBest()
        {
            Play(change: play => play.Score = 100_000);
            Play(change: play => { play.PlayerId = Sam; play.Score = 250_000; play.Players = 2; });

            Assert.That(Count(new AchievementRule { Count = AchievementCount.Total, Stat = "score" }), Is.EqualTo(350_000));
            Assert.That(Count(new AchievementRule { Count = AchievementCount.Best, Stat = "score" }), Is.EqualTo(250_000));
            Assert.That(Count(new AchievementRule
            {
                Count = AchievementCount.Best, Stat = "score", Max = new() { ["players"] = 1 },
            }), Is.EqualTo(100_000));
        }

        [Test]
        public void CountsWithinOneSongOrArtist()
        {
            Play("Queen", "One", play => play.Instrument = Instrument.FiveFretGuitar);
            Play("Queen", "One", play => play.Instrument = Instrument.FiveFretBass);
            Play("Queen", "One", play => play.Instrument = Instrument.FiveFretBass);
            Play("Queen", "Two", play => play.Instrument = Instrument.ProDrums);
            Play("Rush", "Three", play => play.Instrument = Instrument.PartyVocals);

            var onOneSong = Get(new AchievementRule
            {
                Count = AchievementCount.Instruments, Within = AchievementWithin.Song, Target = 4,
                Instruments = new() { "guitar", "bass", "drums", "vocals" },
            });
            Assert.That(onOneSong.Value, Is.EqualTo(2));
            Assert.That(onOneSong.Subject, Is.EqualTo("One"));
            Assert.That(onOneSong.Missing, Is.EqualTo(new[] { "drums", "vocals" }));

            Assert.That(Count(new AchievementRule { Count = AchievementCount.Instruments }), Is.EqualTo(4));
            Assert.That(Count(new AchievementRule { Count = AchievementCount.Plays, Within = AchievementWithin.Song }), Is.EqualTo(3));
            Assert.That(Count(new AchievementRule { Count = AchievementCount.Songs, Within = AchievementWithin.Artist }), Is.EqualTo(2));
            Assert.That(Count(new AchievementRule { Count = AchievementCount.Artists, SongsEach = 2 }), Is.EqualTo(1));
        }

        [Test]
        public void WithoutPlaysEverythingIsAtZero()
        {
            foreach (AchievementCount count in Enum.GetValues(typeof(AchievementCount)))
            {
                var progress = Get(new AchievementRule { Count = count, Target = 1, Stat = "score", Event = "credits" });
                Assert.That(progress.Value, Is.Zero, count.ToString());
                Assert.That(progress.IsReached, Is.False, count.ToString());
                Assert.That(progress.Fraction, Is.Zero, count.ToString());
            }
        }

        [Test]
        public void KnowsWhenATryFollowsAFail()
        {
            Play(change: play => play.Failed = true);
            Play(change: play => play.PlayerId = Sam);
            Play(title: "Other song");
            Assert.That(Play().AfterFail, Is.True);
            Assert.That(Play().AfterFail, Is.False);
        }

        [Test]
        public void KnowsWhenABestScoreIsBeaten()
        {
            Assert.That(Play(change: play => play.Score = 100).BeatBest, Is.False, "first play");
            Assert.That(Play(change: play => play.Score = 100).BeatBest, Is.False, "the same");
            Assert.That(Play(change: play => { play.Score = 200; play.PlayerId = Sam; }).BeatBest, Is.False, "someone else");
            Assert.That(Play(change: play => { play.Score = 200; play.Failed = true; }).BeatBest, Is.False, "failed");
            Assert.That(Play(change: play => { play.Score = null; play.InTour = true; }).BeatBest, Is.False, "in Tour");
            Assert.That(Play(change: play => { play.Score = 150; play.Instrument = Instrument.FiveFretBass; }).BeatBest, Is.False, "bass");
            Assert.That(Play(change: play => play.Score = 101).BeatBest, Is.True);
        }

        #region Careers

        private void AddCareer(string name = "Rock Band 1", string type = "Rock Band", int songs = 2)
        {
            CareerTierInfo CreateTier(string tier, int count, bool isBonus) => new()
            {
                Id = $"{name}/{tier}", Name = tier, IsBonus = isBonus,
                Songs = Enumerable.Range(1, count).Select(i => new CareerSongInfo { Id = $"{name}/{tier}/{i}", Title = $"{tier} {i}" }).ToList(),
            };

            _history.Careers = _history.Careers.Append(new CareerInfo
            {
                Id = name, Name = name, DisplayName = name, Type = type,
                Tiers = { CreateTier("Clubs", songs, false), CreateTier("Halls", songs, false), CreateTier("Bonus", songs, true) },
            }).ToList();
        }

        private void PlayCareer(string career, string tier, Difficulty difficulty = Difficulty.Medium, int stars = 3,
            Instrument instrument = Instrument.FiveFretGuitar, Guid? player = null, int songs = 2)
        {
            for (int i = 1; i <= songs; i++)
            {
                Play("Someone", $"{tier} {i}", play =>
                {
                    play.CareerId = career;
                    play.CareerTierId = $"{career}/{tier}";
                    play.CareerSongId = $"{career}/{tier}/{i}";
                    play.Difficulty = difficulty;
                    play.Stars = stars;
                    play.Instrument = instrument;
                    play.PlayerId = player ?? Alex;
                });
            }
        }

        [Test]
        public void AnExtraCareerOnlyCountsForItsInstrument()
        {
            AddCareer();
            _history.Careers[0].IsExtra = true;
            PlayCareer("Rock Band 1", "Clubs", instrument: Instrument.FiveFretBass);
            PlayCareer("Rock Band 1", "Halls", instrument: Instrument.FiveFretBass);

            var bass = new AchievementRule { Count = AchievementCount.CareerSongs, Instruments = new() { "bass" } };
            Assert.That(Get(bass).IsReached, Is.True);
            Assert.That(Get(new AchievementRule { Count = AchievementCount.Careers, Target = 1 }).Value, Is.Zero);
        }

        [Test]
        public void ACareerNeedsItsMainSongsByAnyone()
        {
            AddCareer();
            Play("Someone", "Halls 1"); // outside the career
            PlayCareer("Rock Band 1", "Clubs", player: Sam);

            var rule = new AchievementRule { Count = AchievementCount.CareerSongs, Careers = new() { "Rock Band 1" } };
            Assert.That(Get(rule).Value, Is.EqualTo(2));
            Assert.That(Get(rule).Target, Is.EqualTo(4));
            Assert.That(Get(rule).Missing, Is.EqualTo(new[] { "Halls 1", "Halls 2" }));

            PlayCareer("Rock Band 1", "Halls");
            Assert.That(Get(rule).IsReached, Is.True);
        }

        [Test]
        public void ACareersDifficultyIsKeptPerSong()
        {
            AddCareer();
            PlayCareer("Rock Band 1", "Clubs", Difficulty.Expert);
            PlayCareer("Rock Band 1", "Halls", Difficulty.Medium);
            PlayCareer("Rock Band 1", "Halls", Difficulty.Hard);
            PlayCareer("Rock Band 1", "Halls", Difficulty.Easy); // doesn't take the Hard ones away

            RuleProgress GetOn(Difficulty difficulty) => Get(new AchievementRule
            {
                Count = AchievementCount.CareerSongs, Careers = new() { "Rock Band 1" }, Difficulty = difficulty,
            });
            Assert.That(GetOn(Difficulty.Hard).IsReached, Is.True);
            Assert.That(GetOn(Difficulty.Expert).Value, Is.EqualTo(2));
        }

        [Test]
        public void ShowsTheCareerClosestToDone()
        {
            AddCareer("Big", songs: 10);
            AddCareer("Small");
            PlayCareer("Big", "Clubs", songs: 4, instrument: Instrument.FiveFretBass);
            PlayCareer("Small", "Clubs", instrument: Instrument.FiveFretBass);
            PlayCareer("Small", "Halls");

            var progress = Get(new AchievementRule { Count = AchievementCount.CareerSongs, Instruments = new() { "bass" } });
            Assert.That(progress.Subject, Is.EqualTo("Small"));
            Assert.That(progress.Value, Is.EqualTo(2));
            Assert.That(progress.Target, Is.EqualTo(4));
        }

        [Test]
        public void CountsCareersAndTheirTypes()
        {
            AddCareer("Rock Band 1");
            AddCareer("Guitar Hero 2", "Guitar Hero");
            AddCareer("Pack", "Custom");
            foreach (string career in new[] { "Rock Band 1", "Pack" })
            {
                PlayCareer(career, "Clubs");
                PlayCareer(career, "Halls");
            }

            Assert.That(Count(new AchievementRule { Count = AchievementCount.Careers }), Is.EqualTo(2));
            Assert.That(Count(new AchievementRule { Count = AchievementCount.Careers, CareerTypes = new() { "Custom" } }), Is.EqualTo(1));
            var types = Get(new AchievementRule
            {
                Count = AchievementCount.CareerTypes, CareerTypes = new() { "Guitar Hero", "Rock Band" }, Target = 2,
            });
            Assert.That(types.Value, Is.EqualTo(1));
            Assert.That(types.Missing, Is.EqualTo(new[] { "Guitar Hero" }));
        }

        [Test]
        public void ATierCanNeedStarsAndASize()
        {
            AddCareer("Small");
            AddCareer("Big", songs: 5);
            PlayCareer("Small", "Clubs", stars: 5);
            PlayCareer("Big", "Halls", stars: 5, songs: 4);

            Assert.That(Get(new AchievementRule { Count = AchievementCount.TierSongs }).Subject, Is.EqualTo("Small: Clubs"));
            var fiveStars = Get(new AchievementRule { Count = AchievementCount.TierSongs, TierSongs = 5, Stars = 5 });
            Assert.That(fiveStars.Subject, Is.EqualTo("Big: Halls"));
            Assert.That(fiveStars.Value, Is.EqualTo(4));
            Assert.That(fiveStars.IsReached, Is.False);
        }

        [Test]
        public void ACareerThatIsNotInstalledCantBeReached()
        {
            Assert.That(Get(new AchievementRule { Count = AchievementCount.CareerSongs, Careers = new() { "Gone" } }).IsReached, Is.False);
        }

        #endregion

        #region Challenges and events

        private static ChallengeResult Challenge(string id, string kind, string type = null, int week = 0, Difficulty difficulty = Difficulty.Medium,
            int stars = 0, int retries = 0, int strikes = 0) => new()
        {
            ChallengeId = id, Name = id, Kind = kind, Type = type ?? kind, Week = GetDate(week * 7), Date = GetDate(week * 7 + 1),
            PlayerId = Alex, PlayerName = "Alex", Difficulty = difficulty, Stars = stars, RetriesUsed = retries, StrikesUsed = strikes,
        };

        [Test]
        public void CountsChallenges()
        {
            _history.Challenges = new[]
            {
                Challenge("d1", "Daily", stars: 12), Challenge("d1", "Daily", stars: 15), Challenge("d2", "Daily", week: 1),
                Challenge("w1", "Weekly", week: 1),
                Challenge("l1", "Long", "The Climb", 1, retries: 2), Challenge("l2", "Long", "The Wall", 2, Difficulty.Hard),
                Challenge("l3", "Long", "The Wall", 3), Challenge("l4", "Long", "Three Strikes", 3, strikes: 1),
            };

            Assert.That(Count(new AchievementRule { Count = AchievementCount.Challenges, ChallengeKinds = new() { "Daily" } }), Is.EqualTo(2));
            Assert.That(Count(new AchievementRule { Count = AchievementCount.Challenges, ChallengeKinds = new() { "Daily" }, Stars = 15 }), Is.EqualTo(1));
            Assert.That(Count(new AchievementRule { Count = AchievementCount.ChallengeTypes, ChallengeKinds = new() { "Long" } }), Is.EqualTo(3));
            Assert.That(Count(new AchievementRule { Count = AchievementCount.Challenges, ChallengeTypes = new() { "The Climb" }, MaxRetries = 0 }), Is.Zero);
            Assert.That(Count(new AchievementRule { Count = AchievementCount.Challenges, ChallengeTypes = new() { "Three Strikes" }, MaxStrikes = 0 }), Is.Zero);
            Assert.That(Count(new AchievementRule { Count = AchievementCount.Challenges, ChallengeTypes = new() { "The Wall" }, Difficulty = Difficulty.Hard }), Is.EqualTo(1));

            var week = Get(new AchievementRule { Count = AchievementCount.ChallengeKinds, Within = AchievementWithin.Week, Target = 3 });
            Assert.That(week.Value, Is.EqualTo(3));
            Assert.That(Get(new AchievementRule
            {
                Count = AchievementCount.Challenges, ChallengeKinds = new() { "Daily" }, Within = AchievementWithin.Week, Target = 7,
            }).Value, Is.EqualTo(1));
        }

        [Test]
        public void CountsEvents()
        {
            _history.Events = new[] { new AchievementEvent { Name = "credits", Date = GetDate(3), PlayerName = "Sam" } };
            var rule = new AchievementRule { Count = AchievementCount.Events, Event = "credits", Target = 1 };
            Assert.That(Get(rule).IsReached, Is.True);
            Assert.That(AchievementEvaluator.FindUnlock(_history, rule).Players, Is.EqualTo("Sam"));
        }

        #endregion

        #region Unlocks

        [Test]
        public void FindsWhoUnlockedItWhenAndWithWhat()
        {
            Play("Queen", "One");
            Play("Rush", "Two", play => { play.PlayerId = Sam; play.PlayerName = "Sam"; });
            Play("Rush", "Three");

            var unlock = AchievementEvaluator.FindUnlock(_history, new AchievementRule { Count = AchievementCount.Songs, Target = 2 });
            Assert.That(unlock.Date, Is.EqualTo(GetDate(2)));
            Assert.That(unlock.Players, Is.EqualTo("Sam"));
            Assert.That(unlock.Song, Is.EqualTo("Two"));
            Assert.That(unlock.Artist, Is.EqualTo("Rush"));
            Assert.That(AchievementEvaluator.FindUnlock(_history, new AchievementRule { Count = AchievementCount.Songs, Target = 4 }), Is.Null);
        }

        [Test]
        public void ABandUnlocksTogetherButABestIsByOne()
        {
            Play("Queen", "One", play => play.Streak = 40);
            AddTo("Queen", "One", play => { play.PlayerId = Sam; play.PlayerName = "Sam"; play.Streak = 120; });

            Assert.That(AchievementEvaluator.FindUnlock(_history, new AchievementRule { Target = 1 }).Players, Is.EqualTo("Alex, Sam"));
            Assert.That(AchievementEvaluator.FindUnlock(_history, new AchievementRule
            {
                Count = AchievementCount.Best, Stat = "streak", Target = 100,
            }).Players, Is.EqualTo("Sam"));
        }

        private static AchievementConfig Parse(string groups, params string[] achievements)
        {
            var config = AchievementConfig.Parse($"{{ \"format\": 1, \"groups\": [{groups}], \"achievements\": [{string.Join(",", achievements)}] }}");
            Assert.That(config.Errors, Is.Empty);
            return config;
        }

        private static string Define(string id, string group, string rule) =>
            $"{{ \"id\": \"{id}\", \"name\": \"{id}\", \"group\": \"{group}\", \"level\": \"Early\", \"text\": \"x\", \"hint\": \"y\", {rule} }}";

        private const string SONG_STEPS = "\"count\": \"songs\", \"steps\": [{ \"target\": 1 }, { \"target\": 3 }, { \"target\": 10 }]";

        [Test]
        public void UnlocksStepsAndKeepsThem()
        {
            Play(title: "One");
            Play(title: "Two");
            Play(title: "Three");
            var config = Parse("{ \"name\": \"Skill\" }", Define("songs", "Skill", SONG_STEPS));
            var overview = AchievementOverview.Create(config, _history, Array.Empty<AchievementUnlock>());

            Assert.That(overview.NewUnlocks.Select(unlock => (unlock.Step, unlock.Song)), Is.EqualTo(new[] { (0, "One"), (1, "Three") }));
            var status = overview.Statuses.Single();
            Assert.That(status.StepsDone, Is.EqualTo(2));
            Assert.That(status.Next.Value, Is.EqualTo(3));
            Assert.That(status.Next.Target, Is.EqualTo(10));

            // Saved: nothing new, even when the songs are gone or the targets go up
            var harder = Parse("{ \"name\": \"Skill\" }", Define("songs", "Skill", SONG_STEPS.Replace("3 }", "8 }")));
            var later = AchievementOverview.Create(harder, new AchievementHistory(), overview.NewUnlocks);
            Assert.That(later.NewUnlocks, Is.Empty);
            Assert.That(later.Statuses.Single().StepsDone, Is.EqualTo(2));
        }

        [Test]
        public void ALowerTargetUnlocksWhatWasDoneBefore()
        {
            Play(title: "One");
            Play(title: "Two");
            var config = Parse("{ \"name\": \"Skill\" }", Define("songs", "Skill", "\"count\": \"songs\", \"target\": 2"));
            Assert.That(AchievementOverview.Create(config, _history, Array.Empty<AchievementUnlock>()).NewUnlocks.Single().Date, Is.EqualTo(GetDate(2)));
        }

        [Test]
        public void NamesTheTourThatUnlockedAStep()
        {
            _history.Tours = new[]
            {
                new TourResult { TourId = "one", Name = "One", Date = GetDate(1), PlayerName = "Alex", Finished = true },
                new TourResult { TourId = "two", Name = "Two", Date = GetDate(2), PlayerName = "Kim", Finished = true },
                new TourResult { TourId = "three", Name = "Three", Date = GetDate(3), PlayerName = "Alex", Finished = true },
            };
            var unlock = AchievementEvaluator.FindUnlock(_history, new AchievementRule { Count = AchievementCount.Tours, Target = 2 });
            Assert.That((unlock.Date, unlock.Players, unlock.Song), Is.EqualTo((GetDate(2), "Kim", "Two")));
        }

        [Test]
        public void HidesInstrumentsUntilSomeonePlaysThem()
        {
            const string PLAYS = "\"count\": \"plays\", \"target\": 5";
            var config = Parse("{ \"name\": \"Skill\" }, " +
                "{ \"name\": \"Bass\", \"appearsAfter\": { \"count\": \"plays\", \"instruments\": [\"bass\"], \"target\": 1 } }, " +
                "{ \"name\": \"Several\", \"appearsAfter\": { \"count\": \"instruments\", \"target\": 2 } }, " +
                "{ \"name\": \"Band\", \"appearsAfter\": { \"count\": \"plays\", \"min\": { \"players\": 2 }, \"target\": 1 } }",
                Define("skill", "Skill", PLAYS), Define("bass", "Bass", PLAYS), Define("several", "Several", PLAYS), Define("band", "Band", PLAYS));
            string[] GetShown() => AchievementOverview.Create(config, _history, Array.Empty<AchievementUnlock>())
                .Statuses.Select(status => status.Achievement.Id).ToArray();

            Play();
            Assert.That(GetShown(), Is.EqualTo(new[] { "skill" }));
            Play(change: play => play.Instrument = Instrument.FiveFretBass);
            Assert.That(GetShown(), Is.EqualTo(new[] { "skill", "bass", "several" }));
            Play(change: play => play.Players = 2);
            Assert.That(GetShown(), Is.EqualTo(new[] { "skill", "bass", "several", "band" }));
        }

        [Test]
        public void ListsWhatIsCloseAndWhatCameCloser()
        {
            var config = Parse("{ \"name\": \"Skill\" }, { \"name\": \"Secrets\", \"secret\": true }",
                Define("far", "Skill", "\"count\": \"songs\", \"target\": 10"),
                Define("near", "Skill", "\"count\": \"songs\", \"target\": 3"),
                Define("other", "Skill", "\"count\": \"songs\", \"artists\": [\"Rush\"], \"target\": 3"),
                Define("secret", "Secrets", "\"count\": \"songs\", \"target\": 4"),
                Define("done", "Skill", "\"count\": \"songs\", \"target\": 1"));
            AchievementOverview Create() => AchievementOverview.Create(config, _history, Array.Empty<AchievementUnlock>());

            Play(title: "One");
            var before = Create();
            Play(title: "Two");
            var after = Create();

            Assert.That(after.GetNearlyThere(5).Select(status => status.Achievement.Id), Is.EqualTo(new[] { "near", "far" }));
            Assert.That(after.GetNearlyThere(1).Select(status => status.Achievement.Id), Is.EqualTo(new[] { "near" }));
            Assert.That(after.GetMoved(before).Select(status => status.Achievement.Id), Is.EqualTo(new[] { "near", "far" }));
            Assert.That(after.GetMoved(after), Is.Empty);
        }

        [Test]
        public void AStepAddedToAFinishedOneIsNotAMove()
        {
            AchievementOverview Create(string steps) => AchievementOverview.Create(Parse("{ \"name\": \"Skill\" }",
                Define("songs", "Skill", $"\"count\": \"songs\", \"steps\": [ {steps} ]")), _history, Array.Empty<AchievementUnlock>());

            Play();
            var before = Create("{ \"target\": 1 }");
            var after = Create("{ \"target\": 1 }, { \"target\": 5 }");

            Assert.That(after.GetMoved(before), Is.Empty);
        }

        [Test]
        public void ASongPlayedTogetherIsOnePlay()
        {
            Play();
            AddTo("Queen", "Bohemian Rhapsody", play => play.PlayerId = Sam);
            Play();

            Assert.That(Count(new AchievementRule { Count = AchievementCount.Plays, Within = AchievementWithin.Song }), Is.EqualTo(2));
        }

        [Test]
        public void ACareerIsNotFinishedWhileSongsAreMissing()
        {
            AddCareer("Guitar Hero", "Guitar Hero");
            PlayCareer("Guitar Hero", "Clubs");
            PlayCareer("Guitar Hero", "Halls");
            var career = _history.Careers.Single();
            career.MissingSongs = new[] { "Free Bird" };
            career.Tiers[1].MissingSongs = new[] { "Free Bird" };

            var whole = Get(new AchievementRule { Count = AchievementCount.CareerSongs });
            Assert.That((whole.Value, whole.Target), Is.EqualTo((4d, 5d)));
            Assert.That(whole.Missing, Is.EqualTo(new[] { "Free Bird" }));
            Assert.That(Count(new AchievementRule { Count = AchievementCount.Careers }), Is.Zero);
            Assert.That(Get(new AchievementRule { Count = AchievementCount.TierSongs }).Subject, Does.EndWith("Clubs"));
        }

        #endregion
    }
}
