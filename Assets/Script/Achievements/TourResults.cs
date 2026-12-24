using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using YARG.Player;
using YARG.Scores;
using YARG.Tour;

namespace YARG.Achievements
{
    /// <summary>Reads the tour runs of all profiles.</summary>
    public static class TourResults
    {
        // By the saved text. Runs that have ended hardly ever change, and reading one takes a while.
        private static readonly Dictionary<string, TourRun> _ended = new();

        public static List<TourResult> GetAll()
        {
            var results = new List<TourResult>();
            var names = ScoreContainer.GetPlayerNames();
            foreach (var records in ScoreContainer.Tours.GetAllRuns().GroupBy(record => record.PlayerId))
            {
                // Tour saves no scores, so the score database may not know the player
                string name = names.GetValueOrDefault(records.Key) ?? PlayerContainer.GetProfileById(records.Key)?.Name ?? "";
                var ended = new List<TourRun>();
                TourResult last = null;
                foreach (var record in records)
                {
                    var run = GetRun(record);
                    var result = TourRunReader.GetResult(run);
                    result.Date = record.EndedAt ?? DateTime.Now;
                    result.PlayerName = name;
                    results.Add(result);
                    if (record.EndedAt != null)
                    {
                        last ??= result;
                        ended.Add(run);
                    }
                }

                if (last != null)
                {
                    // A sync can bring in the run first
                    var profile = ScoreContainer.Tours.GetProfile(records.Key) is { } saved
                        ? JsonConvert.DeserializeObject<TourProfile>(saved.Data)
                        : new TourProfile();
                    last.Rank = TourRunReader.GetRank(profile, ended);
                }
            }

            return results;
        }

        private static TourRun GetRun(TourRunRecord record)
        {
            if (record.EndedAt == null)
            {
                return TourRun.Load(record.Data);
            }

            if (!_ended.TryGetValue(record.Data, out var run))
            {
                run = TourRun.Load(record.Data);
                _ended.Add(record.Data, run);
            }

            return run;
        }
    }
}
