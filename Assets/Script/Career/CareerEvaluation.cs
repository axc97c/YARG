using System;
using System.Collections.Generic;
using System.Linq;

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
            // Set when the song can no longer improve unlock criteria for its tier
            // (e.g. finished for CompletionCount, or 5+ stars for StarCount).
            public bool CriteriaSatisfied;
        }

        public class TierResult
        {
            public Guid TierId;
            public int TierIndex;
            public bool IsBonus;
            public bool Unlocked;
            public bool Completed;
            // Average of the tier's songs' best stars (display value, 0..5 scale)
            public float Stars;
            // Sum of the tier's songs' best stars (used for StarCount unlocks)
            public int StarSum;
            // Number of the tier's songs that have been completed (used for CompletionCount display)
            public int CompletedSongs;
            public int RemainingToUnlock;
            public List<SongResult> Songs = new();
        }

        public int CareerSaveId;
        public List<TierResult> Tiers = new();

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
                        CriteriaSatisfied =
                            tier.UnlockType == UnlockType.StarCount ? bestStars >= 5 : completed,
                    };

                    result.Songs.Add(songResult);
                }

                result.Completed = result.Songs.Count > 0 && result.Songs.All(song => song.Completed);
                result.StarSum = result.Songs.Sum(song => song.BestStars);
                result.CompletedSongs = result.Songs.Count(song => song.Completed);
                result.Stars = result.Songs.Count == 0 ? 0 : (float) result.StarSum / result.Songs.Count;
                evaluation.Tiers.Add(result);
            }

            // Tiers can be played in any order once they are open, so these also count the ones after a tier.
            var counting = evaluation.Tiers.Where((_, index) => !career.Tiers[index].IsBonus || career.Tiers[index].CountsWhenBonus)
                .ToList();
            var totalStars = counting.Sum(tier => tier.StarSum);
            var finishedTiers = counting.Count(tier => tier.Completed);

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
                            result.Unlocked = needed is { Completed: true };
                            result.RemainingToUnlock = needed is null ? 0 : needed.Songs.Count - needed.CompletedSongs;
                            break;
                        }
                    }
                }

                // A tier unlocked by hand on the career page stays unlocked whatever its criteria.
                if (!result.Unlocked && snapshot.TierProgress.Any(progress =>
                        progress.TierId == tier.Id && progress.IsUnlocked))
                {
                    result.Unlocked = true;
                    result.RemainingToUnlock = 0;
                }

                if (!tier.IsBonus)
                {
                    completedCount += result.CompletedSongs;
                }
            }

            return evaluation;
        }
    }
}
