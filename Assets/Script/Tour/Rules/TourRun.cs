using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using YARG.Core;

namespace YARG.Tour
{
    /// <summary>What the player has to do next.</summary>
    public enum TourPhase
    {
        /// <summary>Choose the first perk.</summary>
        StartPerk,
        /// <summary>Look at the stop before its first gig.</summary>
        Stop,
        /// <summary>Choose a song.</summary>
        Songs,
        /// <summary>A song is being played. Found when loading, it means that the game was closed during the song.</summary>
        Playing,
        /// <summary>A song was failed and can be tried again.</summary>
        Failed,
        /// <summary>Choose a perk after a stop.</summary>
        Perks,
        Shop,
        Ended,
    }

    public enum TourOfferKind
    {
        Safe,
        Standard,
        Bold,
    }

    /// <summary>A song that can be picked.</summary>
    public class TourOffer
    {
        public TourOfferKind Kind;
        /// <summary><see cref="TourSong.Path"/></summary>
        public string Path;
        /// <summary>Added to what the song pays, already with perks.</summary>
        public int    Tips;
    }

    /// <summary>What was drawn for a stop when the run started.</summary>
    public class TourStopPlan
    {
        /// <summary>Null if no venue is installed at all.</summary>
        public string Venue;
        public string Objective;
        /// <summary>Null for most stops.</summary>
        public string Twist;
        /// <summary>The number of the chosen set list; null before that, or if the stop has none.</summary>
        public int? Set;
    }

    public enum TourShopItem
    {
        Health,
        Perk,
        Reroll,
        Retry,
    }

    /// <summary>
    /// One attempt at a tour. It decides everything that happens between songs, and is saved as JSON after each step.
    /// It keeps its own copy of the rules, so that editing the files only counts from the next run.
    /// </summary>
    public class TourRun
    {
        public Difficulty Difficulty;
        public TourRules      Rules;
        public TourDefinition Tour;
        /// <summary>All perks that can be offered. After the run only the ones that were held.</summary>
        public List<TourPerk>      Perks      = new();
        /// <summary>The ones used in this run, like <see cref="Twists"/>.</summary>
        public List<TourObjective> Objectives = new();
        public List<TourTwist>     Twists     = new();
        /// <summary>The effects of the upgrades at the start.</summary>
        public List<TourEffect>    UpgradeEffects = new();
        public List<TourStopPlan>  Plans = new();

        public TourPhase Phase;
        /// <summary>The current stop. Stays at the last one that was reached.</summary>
        public int   Stop;
        /// <summary>The current gig of the stop.</summary>
        public int   Gig;
        public float Health;
        public int   Retries;
        /// <summary>Rerolls that stay until used.</summary>
        public int   Rerolls;
        /// <summary>Rerolls that are only for this stop.</summary>
        public int   StopRerolls;
        public int   Tips;
        /// <summary>For the medal, so without the tips a run starts with. Spending doesn't lower it.</summary>
        public int   TipsEarned;
        /// <summary>Ids, in the order they were taken.</summary>
        public List<string> HeldPerks = new();
        /// <summary>Ids of the ones that made room for others.</summary>
        public List<string> GivenUpPerks = new();

        public List<TourOffer> Offers = new();
        /// <summary>The song that is being played or was failed.</summary>
        public TourOffer Playing;
        public int SafePicks;
        /// <summary>Another song was picked at least once while a Bold one was on offer.</summary>
        public bool PassedBold;

        /// <summary>Ids of the perks to choose from, or on show in the shop.</summary>
        public List<string> PerkOffers = new();
        public int PerkSwaps;
        /// <summary>What was bought in the current shop.</summary>
        public Dictionary<TourShopItem, int> Bought = new();

        public bool  Revived;
        /// <summary>Unused star power of the last song, as a part of the bar. Only used with the perk for it.</summary>
        public float StarPower;

        // For goals
        public int   RetriesUsed;
        public bool  Shopped;
        public float LowestHealth;

        public List<TourGigResult> Gigs = new();
        /// <summary>The tour was played to the end.</summary>
        public bool   Finished;
        /// <summary>The id of the medal; null without one.</summary>
        public string Medal;
        /// <summary>The fans this run gave, filled in by <see cref="TourCareer"/>.</summary>
        public TourFans Fans = new();

        private List<TourSong> _songs = new();
        private HashSet<string> _recentSongs = new();
        private Random _random = new();

        [JsonConstructor]
        private TourRun()
        {
        }

        /// <param name="upgradeEffects">Of all levels the player has.</param>
        /// <param name="venues">The names of all venues that are installed.</param>
        /// <param name="earlier">The player's earlier runs, newest first.</param>
        public TourRun(TourConfig config, TourDefinition tour, Difficulty difficulty, IEnumerable<TourEffect> upgradeEffects,
            IReadOnlyCollection<string> venues, IReadOnlyList<TourRun> earlier, Random random)
        {
            Difficulty = difficulty;
            Rules = config.Rules;
            // A copy, because choosing a set list changes the gigs of the stop
            Tour = JsonConvert.DeserializeObject<TourDefinition>(JsonConvert.SerializeObject(tour, TourConfig.SaveSettings), TourConfig.SaveSettings);
            Perks = config.Perks;
            UpgradeEffects = upgradeEffects.ToList();
            Attach(tour.Songs, earlier, random);

            Health = MaxHealth;
            LowestHealth = Health;
            Retries = Rules.Start.Retries;
            Rerolls = Rules.Start.Rerolls;
            GainOnce(new TourEffects(UpgradeEffects));
            Tips = new TourEffects(UpgradeEffects).Count(TourEffectType.StartTips);

            PlanStops(config, venues, earlier);
            OfferPerks(TourPhase.StartPerk);
        }

        /// <summary>
        /// Gives a run what isn't saved with it. Needed after loading.
        /// </summary>
        /// <param name="songs">The songs of the tour that are in the library now.</param>
        /// <param name="earlier">The player's earlier runs, newest first.</param>
        public void Attach(IEnumerable<TourSong> songs, IReadOnlyList<TourRun> earlier, Random random)
        {
            _songs = songs.ToList();
            _recentSongs = earlier.Take(Rules.Songs.AvoidRuns).SelectMany(run => run.Gigs).Select(gig => gig.Path).ToHashSet();
            _random = random;

            // Songs on offer may have been removed since
            Offers.RemoveAll(offer => GetSong(offer) == null);
            bool lostSong = Phase is TourPhase.Playing or TourPhase.Failed && GetSong(Playing) == null;
            if (lostSong || (Phase == TourPhase.Songs && Offers.Count == 0))
            {
                OfferSongs();
            }
        }

        /// <summary>Whether the set list lets the player pick the song of this gig.</summary>
        private bool HasChoice => Set == null || Set.Songs[Gig] == TourSet.CHOICE;

        public string Save() => JsonConvert.SerializeObject(this, TourConfig.SaveSettings);

        /// <summary>
        /// The result needs <see cref="Attach"/> before it can go on. The game was closed if a song was being played, which
        /// counts as failing it, so the run may have ended.
        /// </summary>
        public static TourRun Load(string json)
        {
            var run = JsonConvert.DeserializeObject<TourRun>(json, TourConfig.SaveSettings);
            if (run.Phase == TourPhase.Playing)
            {
                run.FailSong(run.Health, false);
            }

            return run;
        }

        #region What applies now

        [JsonIgnore]
        public TourStop CurrentStop => Tour.Stops[Stop];
        [JsonIgnore]
        public TourStopPlan Plan => Plans[Stop];
        /// <summary>The chosen set list; null before that, or if the stop has none.</summary>
        [JsonIgnore]
        public TourSet Set => Plan.Set is { } set ? CurrentStop.Sets[set] : null;
        /// <summary>Whether a set list has to be chosen before the first gig.</summary>
        [JsonIgnore]
        public bool NeedsSet => Phase == TourPhase.Stop && CurrentStop.Sets.Count > 0;
        [JsonIgnore]
        public TourObjective Objective => Objectives.First(objective => objective.Id == Plan.Objective);
        /// <summary>Null for most stops.</summary>
        [JsonIgnore]
        public TourTwist Twist => GetTwist(Stop);
        [JsonIgnore]
        public int GigsDone => Gigs.Count;
        [JsonIgnore]
        public bool IsHeadliner => Stop == Tour.Stops.Count - 1 && Gig == CurrentStop.Gigs.Count - 1;

        public TourTwist GetTwist(int stop) => Twists.FirstOrDefault(twist => twist.Id == Plans[stop].Twist);

        public TourPerk GetPerk(string id) => Perks.First(perk => perk.Id == id);

        /// <summary>Null if it is no longer in the library.</summary>
        public TourSong GetSong(TourOffer offer) => offer == null ? null : _songs.FirstOrDefault(song => song.Path == offer.Path);

        /// <summary>Everything that applies at the current stop, for songs and song choice.</summary>
        [JsonIgnore]
        public TourEffects Effects => GetEffects(Stop);

        /// <summary>What would apply at a stop with the perks that are held now.</summary>
        public TourEffects GetEffects(int stop)
        {
            var twist = GetTwist(stop);
            var effects = UpgradeEffects.Concat(twist?.Effects ?? Enumerable.Empty<TourEffect>());
            return new TourEffects(twist != null && twist.Has(TourEffectType.DisablePerks)
                ? effects
                : effects.Concat(PerkEffects));
        }

        private IEnumerable<TourEffect> PerkEffects => HeldPerks.SelectMany(id => GetPerk(id).Effects);

        /// <summary>What applies between stops, where the twist is already over.</summary>
        private TourEffects LastingEffects => new(UpgradeEffects.Concat(PerkEffects));

        [JsonIgnore]
        public float MaxHealth => Rules.Health.Start + LastingEffects.Sum(TourEffectType.MaxHealth);

        #endregion

        #region Start

        private void PlanStops(TourConfig config, IReadOnlyCollection<string> venues, IReadOnlyList<TourRun> earlier)
        {
            // The first and last stop never have a twist
            var twists = Shuffle(config.Twists.Where(twist => Tour.TwistPool?.Contains(twist.Id) ?? true)).Take(Tour.Twists).ToList();
            var twistStops = Shuffle(Enumerable.Range(1, Math.Max(0, Tour.Stops.Count - 2))).Take(twists.Count).ToList();
            var recentVenues = earlier.Take(Rules.Songs.AvoidRuns).SelectMany(run => run.Plans).Select(plan => plan.Venue).ToHashSet();
            var allowed = config.Objectives.Where(objective => Tour.Objectives?.Contains(objective.Id) ?? true).ToList();

            for (int i = 0; i < Tour.Stops.Count; i++)
            {
                int twistIndex = twistStops.IndexOf(i);
                var twist = twistIndex == -1 ? null : twists[twistIndex];
                string fixedObjective = Tour.Stops[i].Objective;
                var objective = fixedObjective == null
                    ? PickObjective(i, allowed, twist)
                    : config.Objectives.First(other => other.Id == fixedObjective);
                foreach (var set in Tour.Stops[i].Sets.Where(set => set.Venue != null && !venues.Contains(set.Venue)))
                {
                    set.Venue = null;
                }

                Plans.Add(new TourStopPlan
                {
                    Venue = PickVenue(Tour.Stops[i], venues, recentVenues),
                    Objective = objective.Id,
                    Twist = twist?.Id,
                });

                if (!Objectives.Contains(objective))
                {
                    Objectives.Add(objective);
                }
            }

            Twists = twists;
        }

        /// <summary>
        /// Picks an objective that enough songs fit at every gig of the stop, and that the run doesn't have yet.
        /// </summary>
        private TourObjective PickObjective(int stop, List<TourObjective> allowed, TourTwist twist)
        {
            int first = Tour.Stops.Take(stop).Sum(other => other.Gigs.Count);
            // For the gig with the fewest songs. In a fixed setlist the one song has to fit.
            int CountSongs(TourObjective objective) => Tour.Stops[stop].Gigs.Select((rating, gig) => Tour.FixedSongs
                ? objective.Fits(_songs[Math.Min(first + gig, _songs.Count - 1)]) ? Rules.Songs.ObjectiveMinimum : 0
                : _songs.Count(song => song.Rating == rating && objective.Fits(song))).Min();

            var possible = allowed.Where(objective =>
                !(objective.StarPower && twist != null && twist.Has(TourEffectType.NoStarPower))).ToList();
            if (possible.Count == 0)
            {
                possible = allowed;
            }

            var fitting = possible.Where(objective => CountSongs(objective) >= Rules.Songs.ObjectiveMinimum).ToList();
            if (fitting.Count == 0)
            {
                return possible.OrderByDescending(CountSongs).First();
            }

            var unused = fitting.Except(Objectives).ToList();
            return Pick(unused.Count > 0 ? unused : fitting);
        }

        private string PickVenue(TourStop stop, IReadOnlyCollection<string> installed, HashSet<string> recent)
        {
            var venues = stop.Venues.Where(installed.Contains).ToList();
            if (venues.Count == 0)
            {
                venues = installed.ToList();
            }

            var fresh = venues.Where(venue => !recent.Contains(venue)).ToList();
            return venues.Count == 0 ? null : Pick(fresh.Count > 0 ? fresh : venues);
        }

        /// <summary>Hands out what an upgrade or perk gives just once.</summary>
        private void GainOnce(TourEffects effects)
        {
            Retries += effects.Count(TourEffectType.Retries);
            Rerolls += effects.Count(TourEffectType.Rerolls);
        }

        #endregion

        #region Song choice

        /// <summary>Goes from the overview of a stop to its first gig.</summary>
        /// <param name="set">The number of the set list, if the stop has any.</param>
        public void EnterStop(int set = 0)
        {
            Expect(TourPhase.Stop);
            if (CurrentStop.Sets.Count > 0)
            {
                Plan.Set = set;
                Plan.Venue = Set.Venue ?? Plan.Venue;
                var ratings = CurrentStop.Gigs;
                CurrentStop.Gigs = Set.Songs.Select((name, i) => FindSong(name)?.Rating ?? ratings[Math.Min(i, ratings.Count - 1)]).ToList();
            }

            OfferSongs();
        }

        /// <summary>The song a set list names; null if it leaves it open, or if the song is no longer in the library.</summary>
        private TourSong FindSong(string name) => _songs.FirstOrDefault(song => song.Name == name);

        private void ArriveAtStop()
        {
            Phase = TourPhase.Stop;
            Gig = 0;
            SafePicks = 0;
            StopRerolls = Effects.Count(TourEffectType.StopRerolls);
        }

        private void OfferSongs()
        {
            // A reroll shouldn't bring back what it replaces
            var replaced = Offers.Select(offer => offer.Path).ToHashSet();
            Phase = TourPhase.Songs;
            Playing = null;
            Offers = new List<TourOffer>();

            if (Tour.FixedSongs)
            {
                if (_songs.Count > 0)
                {
                    Offers.Add(CreateOffer(TourOfferKind.Standard, _songs.FirstOrDefault(song => Gigs.All(gig => gig.Path != song.Path)) ?? _songs[^1]));
                }

                return;
            }

            if (Set != null && FindSong(Set.Songs[Gig]) is { } named)
            {
                Offers.Add(CreateOffer(TourOfferKind.Standard, named));
                return;
            }

            int rating = CurrentStop.Gigs[Gig];
            foreach (var kind in GetOfferKinds())
            {
                int kindRating = rating + (GetOfferRules(kind)?.Rating ?? 0);
                var song = PickSong(kindRating, replaced, false);
                if (song != null)
                {
                    Offers.Add(CreateOffer(kind, song));
                    continue;
                }

                // Nothing left at that rating, so show another Standard song, or in the worst case the closest there is
                song = PickSong(rating, replaced, false) ?? PickSong(rating, replaced, true);
                if (song != null)
                {
                    Offers.Add(CreateOffer(TourOfferKind.Standard, song));
                }
            }
        }

        private IEnumerable<TourOfferKind> GetOfferKinds()
        {
            if (!HasChoice)
            {
                return new[] { TourOfferKind.Standard };
            }

            var effects = Effects;
            if (effects.Has(TourEffectType.OnlySongChoices))
            {
                return Enumerable.Repeat(TourOfferKind.Standard, effects.Count(TourEffectType.OnlySongChoices));
            }

            int count = Rules.Songs.Choices + effects.Count(TourEffectType.SongChoices);
            // The headliner comes from the top of the tour's range, so nothing easier
            bool safe = !IsHeadliner && SafePicks < Rules.Songs.SafePerStop;
            return Enumerable.Range(0, count).Select(i =>
                i == count - 1 ? TourOfferKind.Bold :
                i == 0 && safe ? TourOfferKind.Safe : TourOfferKind.Standard);
        }

        private TourOfferRules GetOfferRules(TourOfferKind kind) => kind switch
        {
            TourOfferKind.Safe => Rules.Songs.Safe,
            TourOfferKind.Bold => Rules.Songs.Bold,
            _ => null,
        };

        private TourOffer CreateOffer(TourOfferKind kind, TourSong song)
        {
            float tips = GetOfferRules(kind)?.Tips ?? 0;
            if (kind == TourOfferKind.Bold)
            {
                tips *= Effects.Multiplier(TourEffectType.BoldTips);
            }

            return new TourOffer { Kind = kind, Path = song.Path, Tips = Round(tips) + (Set?.Tips ?? 0) };
        }

        /// <param name="replaced">Songs that were just on offer.</param>
        /// <param name="anyRating">Take the closest rating, and give up all other wishes one by one.</param>
        private TourSong PickSong(int rating, HashSet<string> replaced, bool anyRating)
        {
            var objective = Objective;
            // Never two songs by one artist in a choice, even if that means fewer cards
            var offered = Offers.Select(offer => GetSong(offer).Band).ToHashSet();
            var left = _songs.Where(song => Gigs.All(gig => gig.Path != song.Path) && !offered.Contains(song.Band)).ToList();
            bool BandAllowed(TourSong song) => Gigs.Count(gig => gig.Band == song.Band) < Rules.Songs.PerBand;
            bool Fresh(TourSong song) => !_recentSongs.Contains(song.Path) && !replaced.Contains(song.Path);

            var best = left.Where(song => song.Rating == rating && objective.Fits(song) && BandAllowed(song) &&
                Fresh(song) && (!IsHeadliner || song.Famous)).ToList();
            if (best.Count > 0 || !anyRating)
            {
                return best.Count > 0 ? Pick(best) : null;
            }

            return Shuffle(left)
                .OrderBy(song => objective.Fits(song) ? 0 : 1)
                .ThenBy(song => !IsHeadliner || song.Famous ? 0 : 1)
                .ThenBy(song => BandAllowed(song) ? 0 : 1)
                .ThenBy(song => Math.Abs(song.Rating - rating))
                .ThenBy(song => Fresh(song) ? 0 : 1)
                .FirstOrDefault();
        }

        [JsonIgnore]
        public int RerollsLeft => Rerolls + StopRerolls;
        [JsonIgnore]
        public bool CanReroll => Phase == TourPhase.Songs && RerollsLeft > 0 && RerollsAllowed;
        /// <summary>Whether this gig can have rerolls at all.</summary>
        [JsonIgnore]
        public bool RerollsAllowed => !IsHeadliner && !Tour.FixedSongs && HasChoice && !Effects.Has(TourEffectType.NoRerolls);

        public void Reroll()
        {
            if (!CanReroll)
            {
                throw new InvalidOperationException("No reroll possible");
            }

            if (StopRerolls > 0)
            {
                StopRerolls--;
            }
            else
            {
                Rerolls--;
            }

            OfferSongs();
        }

        /// <summary>Picks a song and starts it. Has to be saved before the song loads, so quitting the game counts.</summary>
        public void StartSong(int offer)
        {
            Expect(TourPhase.Songs);
            Playing = Offers[offer];
            if (Playing.Kind == TourOfferKind.Safe)
            {
                SafePicks++;
            }

            PassedBold |= Playing.Kind != TourOfferKind.Bold && Offers.Any(other => other.Kind == TourOfferKind.Bold);
            Offers.Clear();
            Phase = TourPhase.Playing;
        }

        #endregion

        #region Songs

        /// <summary>The part of the star power bar that is filled when a song starts.</summary>
        [JsonIgnore]
        public float StartStarPower
        {
            get
            {
                var effects = Effects;
                float carried = effects.Has(TourEffectType.KeepStarPower) ? StarPower : 0;
                return Math.Min(1, carried + effects.Sum(TourEffectType.StartStarPower));
            }
        }

        /// <summary>The health that missing 1% of a song costs now.</summary>
        [JsonIgnore]
        public float DamagePerPercent =>
            Tour.Damage * Rules.DifficultyDamage[Difficulty] * Effects.Multiplier(TourEffectType.Damage);

        /// <summary>
        /// The song was failed, quit or restarted. Ends the run if there are no retries.
        /// </summary>
        /// <param name="lowestHealth">The lowest health during the song.</param>
        /// <param name="revived">Whether the revival was used in the song. It stays used.</param>
        public void FailSong(float lowestHealth, bool revived)
        {
            Expect(TourPhase.Playing);
            LowestHealth = Math.Min(LowestHealth, lowestHealth);
            Revived |= revived;
            if (Retries > 0)
            {
                Phase = TourPhase.Failed;
            }
            else
            {
                End(false);
            }
        }

        /// <summary>Uses a retry to play the failed song again. Like with a new song, save before it loads.</summary>
        public void Retry()
        {
            Expect(TourPhase.Failed);
            Retries--;
            RetriesUsed++;
            Health = Math.Min(MaxHealth, Math.Max(Health, Rules.Health.RetryMinimum));
            Phase = TourPhase.Playing;
        }

        /// <summary>Counts a song that was played to the end and moves on to what comes next.</summary>
        public TourGigResult FinishSong(TourSongStats stats)
        {
            Expect(TourPhase.Playing);
            var song = GetSong(Playing);
            var effects = Effects;
            var result = new TourGigResult
            {
                Stop = Stop,
                Path = song.Path,
                Title = song.Title,
                Artist = song.Artist,
                Band = song.Band,
                Rating = song.Rating,
                Offer = Playing.Kind,
                Venue = Plan.Venue,
                Objective = Plan.Objective,
                Stats = stats,
                HealthBefore = Health,
            };

            result.StarTips = stats.Stars * Rules.Tips.PerStar;
            result.ObjectiveTips = Round(GetObjectiveTips(stats.Objective) * effects.Multiplier(TourEffectType.ObjectiveTips));
            result.OfferTips = Playing.Tips;
            result.PerkTips = SumForSong(effects, TourEffectType.SongTips, stats);
            result.TwistTips = Twist?.Tips ?? 0;
            result.Tips = Math.Max(0,
                result.StarTips + result.ObjectiveTips + result.OfferTips + result.PerkTips + result.TwistTips);

            float recovered = SumForSong(effects, TourEffectType.SongHealth, stats) + (stats.Stars >= 5 ? Rules.Health.FiveStars : 0);
            Health = Math.Min(MaxHealth, stats.Health + recovered);
            result.HealthAfter = Health;

            LowestHealth = Math.Min(LowestHealth, stats.LowestHealth);
            Revived |= stats.Revived;
            StarPower = stats.StarPowerLeft;
            Tips += result.Tips;
            TipsEarned += result.Tips;
            Gigs.Add(result);
            Playing = null;

            Gig++;
            if (Gig < CurrentStop.Gigs.Count)
            {
                OfferSongs();
            }
            else if (Stop == Tour.Stops.Count - 1)
            {
                Gig--;
                End(true);
            }
            else
            {
                var lasting = LastingEffects;
                Health = Math.Min(MaxHealth, Health + Rules.Health.LeaveStop + lasting.Sum(TourEffectType.StopRecovery));
                OfferPerks(TourPhase.Perks);
            }

            return result;
        }

        /// <summary>The tips for an objective, before perks and twists. Only the full result pays everything.</summary>
        public int GetObjectiveTips(float result) => (int) Math.Floor(Math.Clamp(result, 0, 1) * Rules.Tips.Objective + 0.0001f);

        private static int SumForSong(TourEffects effects, TourEffectType type, TourSongStats stats) => (int) effects.Get(type)
            .Where(effect => stats.Stars >= (effect.MinStars ?? 0) && stats.Activations >= (effect.MinActivations ?? 0) &&
                (stats.FullCrowdMeter || !effect.FullCrowdMeter))
            .Sum(effect => effect.Value);

        #endregion

        #region Perks and shop

        [JsonIgnore]
        public bool PerksFull => HeldPerks.Count >= Rules.Perks.Limit;

        private void OfferPerks(TourPhase phase)
        {
            var effects = LastingEffects;
            Phase = phase;
            PerkSwaps = effects.Count(TourEffectType.PerkSwaps);
            PerkOffers = DrawPerks(phase == TourPhase.StartPerk
                ? Rules.Start.PerkChoices + effects.Count(TourEffectType.StartPerkChoices)
                : Rules.Perks.Choices);
        }

        private List<string> DrawPerks(int count)
        {
            float progress = Tour.Stops.Count < 2 ? 0 : (float) Stop / (Tour.Stops.Count - 1);
            float rareChance = Rules.Perks.RareChance + progress * (Rules.Perks.RareChanceAtEnd - Rules.Perks.RareChance);
            // Swapping shouldn't bring back what it replaces, unless there is nothing else
            var left = Shuffle(Perks.Where(perk => !HeldPerks.Contains(perk.Id)))
                .OrderBy(perk => PerkOffers.Contains(perk.Id) ? 1 : 0).ToList();

            var result = new List<string>();
            while (result.Count < count && left.Count > 0)
            {
                bool rare = _random.NextDouble() < rareChance;
                var perk = left.FirstOrDefault(perk => perk.Rare == rare) ?? left[0];
                left.Remove(perk);
                result.Add(perk.Id);
            }

            return result;
        }

        public void SwapPerks()
        {
            if (PerkSwaps < 1 || Phase is not (TourPhase.StartPerk or TourPhase.Perks))
            {
                throw new InvalidOperationException("No perk swap possible");
            }

            PerkSwaps--;
            PerkOffers = DrawPerks(PerkOffers.Count);
        }

        /// <summary>Takes one of the free perks and moves on.</summary>
        /// <param name="replace">The perk to give up, if no more can be held.</param>
        public void TakePerk(string id, string replace = null)
        {
            if (Phase is not (TourPhase.StartPerk or TourPhase.Perks))
            {
                throw new InvalidOperationException("No perk choice now");
            }

            AddPerk(id, replace);
            LeavePerks();
        }

        /// <summary>Keeps the perks as they are. Only for when taking one would mean giving up another.</summary>
        public void SkipPerk()
        {
            Expect(TourPhase.Perks);
            if (!PerksFull && PerkOffers.Count > 0)
            {
                throw new InvalidOperationException("There is room for a perk");
            }

            LeavePerks();
        }

        private void LeavePerks()
        {
            PerkOffers.Clear();
            if (Phase == TourPhase.StartPerk)
            {
                ArriveAtStop();
                return;
            }

            Phase = TourPhase.Shop;
            Bought.Clear();
            PerkOffers = DrawPerks(Rules.Shop.PerkChoices + LastingEffects.Count(TourEffectType.ShopPerkChoices));
        }

        private void AddPerk(string id, string replace)
        {
            if (!PerkOffers.Contains(id) || PerksFull != (replace != null) || (replace != null && !HeldPerks.Contains(replace)))
            {
                throw new InvalidOperationException("This perk can't be taken");
            }

            if (HeldPerks.Remove(replace))
            {
                GivenUpPerks.Add(replace);
            }

            HeldPerks.Add(id);
            PerkOffers.Remove(id);
            GainOnce(new TourEffects(GetPerk(id).Effects));
        }

        /// <param name="perk">Which one, for <see cref="TourShopItem.Perk"/>.</param>
        public int GetPrice(TourShopItem item, string perk = null)
        {
            int price = item switch
            {
                TourShopItem.Health => Rules.Shop.HealthPrice,
                TourShopItem.Perk => GetPerk(perk).Rare ? Rules.Shop.RarePerkPrice : Rules.Shop.PerkPrice,
                TourShopItem.Reroll => Rules.Shop.RerollPrice,
                _ => Rules.Shop.RetryPrice,
            };
            return Round(price * LastingEffects.Multiplier(TourEffectType.ShopPrices));
        }

        /// <summary>Whether the shop has any left, apart from the price.</summary>
        public bool IsInStock(TourShopItem item)
        {
            Bought.TryGetValue(item, out int bought);
            return item switch
            {
                TourShopItem.Health => Health < MaxHealth,
                TourShopItem.Perk => bought < Rules.Shop.PerkLimit && PerkOffers.Count > 0,
                TourShopItem.Reroll => bought < Rules.Shop.RerollLimit,
                _ => bought < Rules.Shop.RetryLimit,
            };
        }

        public bool CanBuy(TourShopItem item, string perk = null) =>
            Phase == TourPhase.Shop && IsInStock(item) && GetPrice(item, perk) <= Tips;

        /// <param name="replace">The perk to give up, if a perk is bought and no more can be held.</param>
        public void Buy(TourShopItem item, string perk = null, string replace = null)
        {
            if (!CanBuy(item, perk))
            {
                throw new InvalidOperationException($"Can't buy {item}");
            }

            // The new perk may change prices, so this comes first
            int price = GetPrice(item, perk);
            switch (item)
            {
                case TourShopItem.Health:
                    Health = Math.Min(MaxHealth, Health + Rules.Shop.Health);
                    break;
                case TourShopItem.Perk:
                    AddPerk(perk, replace);
                    break;
                case TourShopItem.Reroll:
                    Rerolls++;
                    break;
                case TourShopItem.Retry:
                    Retries++;
                    break;
            }

            Tips -= price;
            Bought[item] = Bought.TryGetValue(item, out int bought) ? bought + 1 : 1;
            Shopped = true;
        }

        public void LeaveShop()
        {
            Expect(TourPhase.Shop);
            PerkOffers.Clear();
            Stop++;
            ArriveAtStop();
        }

        #endregion

        /// <summary>Ends the run early. What was earned still counts.</summary>
        public void GiveUp()
        {
            if (Phase != TourPhase.Ended)
            {
                End(false);
            }
        }

        private void End(bool finished)
        {
            Phase = TourPhase.Ended;
            Finished = finished;
            Offers.Clear();
            PerkOffers.Clear();
            Perks = HeldPerks.Select(GetPerk).ToList();
            if (finished)
            {
                int medals = Enumerable.Range(0, Rules.Medals.Count).Count(i => TipsEarned >= Tour.GetMedalTips(Rules, i));
                Medal = medals == 0 ? null : Rules.Medals[medals - 1].Id;
            }
        }

        private void Expect(TourPhase phase)
        {
            if (Phase != phase)
            {
                throw new InvalidOperationException($"The run is in phase {Phase}, not {phase}");
            }
        }

        private static int Round(float value) => (int) Math.Round(value, MidpointRounding.AwayFromZero);

        private T Pick<T>(IReadOnlyList<T> list) => list[_random.Next(list.Count)];

        private List<T> Shuffle<T>(IEnumerable<T> items) => items.OrderBy(_ => _random.Next()).ToList();
    }
}
