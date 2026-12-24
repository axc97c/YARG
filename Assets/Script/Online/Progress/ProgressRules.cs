using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace YARG.Online.Progress
{
    /// <summary>
    /// Brings two versions of the same item together, so that nothing is lost: everything either of them has, and the best
    /// result where only one can stay. The rules are listed in docs/progress-sync.md.
    /// </summary>
    public static class ProgressRules
    {
        /// <summary>False for items that are the same wherever they are, such as a song that was played.</summary>
        public static bool CanDiffer(ProgressData data) => data is not (PlayerData or PlayData or EventData);

        /// <param name="localChanged">
        /// False when this copy still has the version it last synced, so the other one is simply newer. Otherwise this
        /// copy's version stays if they are as good, because the other can be an older one of its own.
        /// </param>
        public static ProgressData Merge(ProgressData local, ProgressData remote, bool localChanged) => (local, remote) switch
        {
            (CareerData a, CareerData b)           => Merge(a, b),
            (ChallengeData a, ChallengeData b)     => Merge(a, b),
            (TourData a, TourData b)               => localChanged && !IsBetter(b, a) ? a : b,
            (TourProfileData a, TourProfileData b) => Merge(a, b, localChanged),
            (UnlockData a, UnlockData b)           => a.Date < b.Date ? a : b,
            _                                      => local,
        };

        #region Careers

        private static CareerData Merge(CareerData a, CareerData b) => new()
        {
            Career = a.Career,
            Players = a.Players,
            Number = a.Number,
            Version = Math.Max(a.Version, b.Version),
            Created = Earliest(a.Created, b.Created).Value,
            LastPlayed = a.LastPlayed > b.LastPlayed || b.LastPlayed == null ? a.LastPlayed : b.LastPlayed,
            Completed = Earliest(a.Completed, b.Completed),
            Deleted = a.Deleted || b.Deleted,
            Songs = a.Songs.Concat(b.Songs).GroupBy(song => (song.Id, song.Date))
                // A song can be here before its score is
                .Select(same => same.OrderByDescending(song => song.Play != null).First()).ToList(),
            Tiers = a.Tiers.Concat(b.Tiers).GroupBy(tier => tier.Id).Select(same => new CareerTierData
            {
                Id = same.Key,
                Index = same.Min(tier => tier.Index),
                Unlocked = same.Min(tier => tier.Unlocked),
                Completed = same.Min(tier => tier.Completed),
                Seen = same.Any(tier => tier.Seen),
                BonusSeen = same.Any(tier => tier.BonusSeen),
            }).ToList(),
        };

        /// <summary>
        /// When a career was started again on one copy, the songs and tiers of the other copy that it didn't know about then.
        /// They belong in the save that is played now, or they would be lost with the old one.
        /// </summary>
        /// <returns>Null if there are none.</returns>
        public static CareerData GetMissedByRestart(CareerData local, CareerData remote)
        {
            if (local.Deleted == remote.Deleted)
            {
                return null;
            }

            var (deleted, played) = local.Deleted ? (local, remote) : (remote, local);
            var songs = played.Songs.Where(song => !deleted.Songs.Any(other => (other.Id, other.Date) == (song.Id, song.Date))).ToList();
            var tiers = played.Tiers.Where(tier => !deleted.Tiers.Any(other => other.Id == tier.Id)).ToList();
            // Only looking at a career already opens its first tier
            return songs.Count == 0 && tiers.All(tier => tier.Index == 0) ? null : new CareerData
            {
                Career = played.Career,
                Players = played.Players,
                Version = played.Version,
                Songs = songs,
                Tiers = tiers,
            };
        }

        #endregion

        #region Challenges

        private static ChallengeData Merge(ChallengeData a, ChallengeData b) => new()
        {
            Player = a.Player,
            Challenge = a.Challenge,
            Completed = Earliest(a.Completed, b.Completed),
            Runs = a.Runs.Concat(b.Runs).GroupBy(run => run.Started).Select(same => same.First()).ToList(),
            // An attempt is saved when the song starts, and gets its result later
            Attempts = a.Attempts.Concat(b.Attempts).GroupBy(attempt => (attempt.Started, attempt.Song))
                .Select(same => same.OrderByDescending(attempt => attempt.Result != 0).First()).ToList(),
        };

        #endregion

        #region Tours

        /// <summary>Which of two ways the same run went on is the one to keep. A finished tour always has the most gigs.</summary>
        private static bool IsBetter(TourData a, TourData b)
        {
            var (first, second) = (GetProgress(a), GetProgress(b));
            return first.Gigs != second.Gigs ? first.Gigs > second.Gigs
                : first.Ended != second.Ended ? first.Ended
                : first.Tips > second.Tips;
        }

        private static (int Gigs, bool Ended, int Tips) GetProgress(TourData tour)
        {
            var run = JObject.Parse(tour.Run);
            return ((run.GetValue("gigs", StringComparison.OrdinalIgnoreCase) as JArray)?.Count ?? 0, tour.Ended != null,
                (int?) run.GetValue("tipsEarned", StringComparison.OrdinalIgnoreCase) ?? 0);
        }

        private static TourProfileData Merge(TourProfileData a, TourProfileData b, bool localChanged)
        {
            var merged = new TourProfileData
            {
                Player = a.Player,
                // Together they could need more points than there are, and then all would be handed back
                Upgrades = localChanged && a.Upgrades.Values.Sum() >= b.Upgrades.Values.Sum() ? a.Upgrades : b.Upgrades,
            };
            foreach (var goal in a.Goals.Concat(b.Goals))
            {
                // The sum only makes both copies choose the same
                if (!merged.Goals.TryGetValue(goal.Key, out var steps) || goal.Value.Count > steps.Count ||
                    (goal.Value.Count == steps.Count && goal.Value.Sum() > steps.Sum()))
                {
                    merged.Goals[goal.Key] = goal.Value;
                }
            }

            return merged;
        }

        #endregion

        public static DateTime? Earliest(DateTime? a, DateTime? b) => a < b || b == null ? a : b;
    }
}
