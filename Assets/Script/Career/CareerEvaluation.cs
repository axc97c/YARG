using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core;
using YARG.Scores;

namespace YARG.Career
{
    // Computed career progress for a single save: best stars per song, tier stars, and unlock state.
    // Evaluated above the database layer from raw rows (CareerProgressSnapshot), never from general
    // score records.
    public class CareerEvaluation
    {
        public class SongResult
        {
            public Guid CareerSongId;
            public int SongIndex;
            public bool Completed;
            public int BestStars;
            /// <summary>The score the best stars were got with, in a band that of its first player; null if it isn't known.</summary>
            public PlayerScoreRecord BestScore;
            /// <summary>The hardest difficulty it was finished on, in a band the lowest of its players; null if that isn't known.</summary>
            public Difficulty? CompletedOn;
            // Set when the song can no longer improve unlock criteria for its tier
            // (e.g. finished for CompletionCount, or 5+ stars for StarCount).
            public bool CriteriaSatisfied;
            /// <summary>Whether it can be played once its tier is open.</summary>
            public bool Open;
            /// <summary>What it takes to open it: songs or stars, by the rule of the song.</summary>
            public int RemainingToOpen;
            /// <summary>What it still costs to open it; null if it isn't for sale.</summary>
            public int? Price;
        }

        public class TierResult
        {
            public Guid TierId;
            public int TierIndex;
            public bool IsBonus;
            public bool Unlocked;
            public bool Completed;
            /// <summary>Whether enough of it is finished to go on: everything, or one song less where that is allowed.</summary>
            public bool Passed;
            // Average of the tier's songs' best stars (display value, 0..5 scale)
            public float Stars;
            // Sum of the tier's songs' best stars (used for StarCount unlocks)
            public int StarSum;
            // Number of the tier's songs that have been completed (used for CompletionCount display)
            public int CompletedSongs;
            public int RemainingToUnlock;
            /// <summary>What it still costs to open it; null if it isn't for sale, or not yet.</summary>
            public int? Price;
            public List<SongResult> Songs = new();
        }

        public int CareerSaveId;
        public List<TierResult> Tiers = new();
        /// <summary>The money that is left; null in a career without money.</summary>
        public int? Cash;
        /// <summary>
        /// The lowest of the difficulties its songs were done on, once every tier but the bonus tiers is finished; null before that, or
        /// if it isn't known for every song.
        /// </summary>
        public Difficulty? CompletedOn;

        /// <summary>The id a bought tier or song has among the unlocked tiers.</summary>
        public static Guid GetPurchaseId(Guid tierOrSongId) =>
            new(tierOrSongId.ToByteArray().Select(value => (byte) ~value).ToArray());

        public static CareerEvaluation Evaluate(CareerPreset career, CareerProgressSnapshot snapshot)
        {
            var evaluation = new CareerEvaluation
            {
                CareerSaveId = snapshot.CareerSaveId,
            };

            // Best stars per song: max BandStars across all committed completions for that song.
            var bestStarsBySong = new Dictionary<Guid, int>();
            foreach (var completion in snapshot.Completions)
            {
                if (!bestStarsBySong.TryGetValue(completion.CareerSongId, out var currentBest) ||
                    completion.BandStars > currentBest)
                {
                    bestStarsBySong[completion.CareerSongId] = completion.BandStars;
                }
            }

            var scores = snapshot.Scores.ToLookup(score => score.GameRecordId);
            var bestScores = snapshot.Completions.GroupBy(play => play.CareerSongId).ToDictionary(plays => plays.Key,
                plays => scores[plays.OrderByDescending(play => play.BandStars).ThenByDescending(play => play.BandScore)
                    .First().GameRecordId].FirstOrDefault());

            var playedOn = snapshot.Scores.GroupBy(score => score.GameRecordId)
                .ToDictionary(play => play.Key, play => play.Min(score => score.Difficulty));
            var completedOn = snapshot.Completions
                .Where(play => playedOn.ContainsKey(play.GameRecordId))
                .GroupBy(play => play.CareerSongId)
                .ToDictionary(plays => plays.Key, plays => plays.Max(play => playedOn[play.GameRecordId]));

            var easyPlays = snapshot.Scores.Where(score => score.Difficulty <= career.SkipSongOn)
                .Select(score => score.GameRecordId).ToHashSet();
            var easySongs = snapshot.Completions.Where(completion => easyPlays.Contains(completion.GameRecordId))
                .Select(completion => completion.CareerSongId).ToHashSet();

            var bought = snapshot.TierProgress.Where(progress => progress.IsUnlocked).Select(progress => progress.TierId).ToHashSet();

            var completedCount = 0;

            for (var tierIndex = 0; tierIndex < career.Tiers.Count; tierIndex++)
            {
                var tier = career.Tiers[tierIndex];
                var result = new TierResult
                {
                    TierId = tier.Id,
                    TierIndex = tierIndex,
                    IsBonus = tier.IsBonus,
                };

                for (var songIndex = 0; songIndex < tier.Songs.Length; songIndex++)
                {
                    var song = tier.Songs[songIndex];
                    var completed = bestStarsBySong.ContainsKey(song.Id);
                    var bestStars = bestStarsBySong.GetValueOrDefault(song.Id);
                    var songResult = new SongResult
                    {
                        CareerSongId = song.Id,
                        SongIndex = songIndex,
                        Completed = completed,
                        BestStars = bestStars,
                        BestScore = bestScores.GetValueOrDefault(song.Id),
                        CompletedOn = completedOn.TryGetValue(song.Id, out var difficulty) ? difficulty : null,
                        CriteriaSatisfied =
                            tier.UnlockType == UnlockType.StarCount ? bestStars >= 5 : completed,
                    };

                    result.Songs.Add(songResult);
                }

                result.Completed = result.Songs.Count > 0 && result.Songs.All(song => song.Completed);
                result.StarSum = result.Songs.Sum(song => song.BestStars);
                result.CompletedSongs = result.Songs.Count(song => song.Completed);
                result.Passed = result.Songs.Count > 0 &&
                    result.CompletedSongs + GetSkipped(tier, result, result.Songs.Count) >= result.Songs.Count;
                result.Stars = result.Songs.Count == 0 ? 0 : (float) result.StarSum / result.Songs.Count;
                evaluation.Tiers.Add(result);
            }

            // Tiers can be played in any order once they are open, so these also count the ones after a tier.
            var counting = evaluation.Tiers.Where((_, index) => !career.Tiers[index].IsBonus || career.Tiers[index].CountsWhenBonus)
                .ToList();
            var totalStars = counting.Sum(tier => tier.StarSum);
            var finishedTiers = counting.Count(tier => tier.Passed);

            for (var tierIndex = 0; tierIndex < career.Tiers.Count; tierIndex++)
                OpenSongs(career.Tiers[tierIndex], evaluation.Tiers[tierIndex]);

            if (career.Cash != null)
                evaluation.Cash = GetCash();

            for (var tierIndex = 0; tierIndex < career.Tiers.Count; tierIndex++)
            {
                var tier = career.Tiers[tierIndex];
                var result = evaluation.Tiers[tierIndex];

                // The first tier is always unlocked. Otherwise, progress in the regular tiers must meet this
                // tier's unlock criteria: most bonus tiers are excluded from unlocking other tiers.
                if (tierIndex == 0)
                {
                    result.Unlocked = true;
                }
                else
                {
                    switch (tier.UnlockType)
                    {
                        case UnlockType.CompletionCount:
                        {
                            result.Unlocked = completedCount >= tier.UnlockCriteria;

                            result.RemainingToUnlock = Math.Max(0, tier.UnlockCriteria - completedCount);
                            break;
                        }
                        case UnlockType.StarCount:
                        {
                            result.Unlocked = totalStars >= tier.UnlockCriteria || completedCount >= tier.UnlockSongs;
                            result.RemainingToUnlock = Math.Max(0, tier.UnlockCriteria - totalStars);
                            break;
                        }
                        case UnlockType.TierCount:
                        {
                            result.Unlocked = finishedTiers >= tier.UnlockCriteria;
                            result.RemainingToUnlock = Math.Max(0, tier.UnlockCriteria - finishedTiers);
                            break;
                        }
                        case UnlockType.TierFinished:
                        {
                            var needed = evaluation.Tiers.ElementAtOrDefault(tier.UnlockCriteria - 1);
                            result.Unlocked = needed is { Passed: true };
                            result.RemainingToUnlock = needed is null ? 0 : needed.Songs.Count - needed.CompletedSongs;
                            break;
                        }
                    }
                }

                if (result.Unlocked && tier.Price != null && !IsBought(tier.Id))
                {
                    result.Unlocked = false;
                    result.Price = tier.Price;
                }

                // A tier unlocked by hand on the career page stays unlocked whatever its criteria.
                if (!result.Unlocked && snapshot.TierProgress.Any(progress =>
                        progress.TierId == tier.Id && progress.IsUnlocked))
                {
                    result.Unlocked = true;
                    result.RemainingToUnlock = 0;
                    result.Price = null;
                }

                if (!tier.IsBonus)
                {
                    completedCount += result.Passed ? result.Songs.Count : result.CompletedSongs;
                }
            }

            var mainTiers = evaluation.Tiers.Where(tier => !tier.IsBonus).ToList();
            var doneSongs = mainTiers.SelectMany(tier => tier.Songs).Where(song => song.Completed).ToList();
            if (mainTiers.All(tier => tier.Passed) && doneSongs.All(song => song.CompletedOn != null))
                evaluation.CompletedOn = doneSongs.Min(song => song.CompletedOn);

            return evaluation;

            bool IsBought(Guid tierOrSongId) => bought.Contains(GetPurchaseId(tierOrSongId));

            int GetCash()
            {
                var difficulties = snapshot.Scores.GroupBy(score => score.GameRecordId)
                    .ToDictionary(play => play.Key, play => play.Max(score => score.Difficulty));
                var paid = snapshot.Completions.GroupBy(completion => completion.CareerSongId).ToDictionary(plays => plays.Key,
                    plays => plays.Max(play => career.Cash.GetPay(
                        difficulties.GetValueOrDefault(play.GameRecordId, Difficulty.Easy), play.BandStars)));

                var ids = career.Tiers.SelectMany(tier => tier.Songs).Select(song => song.Id).ToHashSet();
                int paidTiers = evaluation.Tiers.Count(tier => !tier.IsBonus && tier.Passed &&
                    tier.Songs.All(song => !song.Completed || paid[song.CareerSongId] > 0));
                int spent = career.Tiers.Where(tier => IsBought(tier.Id)).Sum(tier => tier.Price ?? 0) +
                    career.Tiers.SelectMany(tier => tier.Songs).Where(song => IsBought(song.Id)).GroupBy(song => song.Id)
                        .Sum(same => same.First().Price ?? 0);
                return career.Cash.Start + paid.Where(song => ids.Contains(song.Key)).Sum(song => song.Value) +
                    career.Cash.Tiers.Take(paidTiers).Sum() - spent;
            }

            // How many of the first songs of a tier count as done without being finished: none or one.
            int GetSkipped(CareerTier tier, TierResult result, int count) =>
                result.Songs.Any(song => easySongs.Contains(song.CareerSongId)) &&
                result.Songs.Take(count).Any(song => !song.Completed && tier.Songs[song.SongIndex] is { IsBoss: false, IsEncore: false })
                    ? 1
                    : 0;

            void OpenSongs(CareerTier tier, TierResult result)
            {
                foreach (var song in result.Songs)
                {
                    var rule = tier.Songs[song.SongIndex];
                    if (rule.OpensAfterSongs is { } songs)
                    {
                        int before = song.SongIndex;
                        int done = result.Songs.Take(before).Count(other => other.Completed);
                        if (rule.IsBoss || rule.IsEncore)
                            done += GetSkipped(tier, result, before);
                        song.RemainingToOpen = Math.Max(0, Math.Min(songs, before) - done);
                    }
                    else if (rule.OpensAtTierStars is { } tierStars)
                    {
                        song.RemainingToOpen = Math.Max(0, tierStars - result.StarSum);
                    }
                    else if (rule.OpensAtCareerStars is { } careerStars)
                    {
                        song.RemainingToOpen = Math.Max(0, careerStars - totalStars);
                    }

                    if (!song.Completed && rule.Price != null && !IsBought(song.CareerSongId) &&
                        snapshot.CareerVersion is 0 or >= CareerPreset.VERSION_WITH_SONG_PRICES)
                    {
                        song.Price = rule.Price;
                    }

                    song.Open = song.Completed || (song.RemainingToOpen == 0 && song.Price == null);
                }

                // Too few stars never leave a tier without anything new to play: then the next song opens anyway.
                if (result.Songs.All(song => song.Completed || !song.Open))
                {
                    var next = result.Songs.Where(song => !song.Open && song.Price == null).OrderBy(song => song.RemainingToOpen).FirstOrDefault();
                    if (next != null)
                    {
                        next.Open = true;
                        next.RemainingToOpen = 0;
                    }
                }
            }
        }
    }
}
