using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using YARG.Challenges;
using YARG.Core;
using YARG.Scores;

namespace YARG.Achievements
{
    /// <summary>Reads the completed challenges of all profiles.</summary>
    public static class ChallengeResults
    {
        /// <summary>
        /// One result for each completed open challenge, and one for each run that reached the goal of a run challenge.
        /// </summary>
        public static List<ChallengeResult> GetAll()
        {
            var results = new List<ChallengeResult>();
            var database = ScoreContainer.Challenges;
            var completions = database.GetAllCompletions();
            if (completions.Count == 0)
            {
                return results;
            }

            var challenges = ChallengeContainer.Challenges.ToDictionary(challenge => challenge.Id);
            var names = ScoreContainer.GetPlayerNames();
            foreach (var player in completions.GroupBy(completion => completion.PlayerId))
            {
                var attempts = database.GetAttempts(player.Key).ToLookup(attempt => attempt.ChallengeId);
                foreach (var completion in player)
                {
                    var challenge = challenges.GetValueOrDefault(completion.ChallengeId);
                    var found = GetResults(challenge, completion, attempts[completion.ChallengeId].ToList());
                    foreach (var result in found)
                    {
                        AddChallenge(result, completion.ChallengeId, challenge);
                        result.PlayerId = player.Key;
                        result.PlayerName = names.GetValueOrDefault(player.Key, "");
                    }

                    results.AddRange(found);
                }
            }

            return results;
        }

        private static List<ChallengeResult> GetResults(Challenge challenge, ChallengeCompletion completion,
            List<ChallengeAttempt> attempts)
        {
            var results = new List<ChallengeResult>();
            if (challenge is { Limits: { Run: true } })
            {
                foreach (var run in attempts.GroupBy(attempt => attempt.RunId))
                {
                    var progress = ChallengeProgress.Evaluate(challenge, run);
                    if (progress.GoalMet)
                    {
                        var last = run.OrderBy(attempt => attempt.StartedAt).ThenBy(attempt => attempt.Id).Last();
                        results.Add(CreateResult(progress, GetLowestDifficulty(run), last.StartedAt.AddSeconds(last.Seconds)));
                    }
                }
            }
            else if (challenge != null)
            {
                // Which songs were needed is up to the player, so find the highest difficulty that is enough by itself
                foreach (var difficulty in attempts.Select(attempt => attempt.Difficulty).Distinct()
                    .OrderByDescending(difficulty => difficulty))
                {
                    if (ChallengeProgress.Evaluate(challenge, attempts.Where(attempt => attempt.Difficulty >= difficulty)).GoalMet)
                    {
                        results.Add(CreateResult(ChallengeProgress.Evaluate(challenge, attempts), difficulty, completion.CompletedAt));
                        break;
                    }
                }
            }

            if (results.Count == 0)
            {
                // Completed all the same, but its file has changed since or is gone
                results.Add(new ChallengeResult
                {
                    Date = completion.CompletedAt,
                    Difficulty = GetLowestDifficulty(attempts),
                    Stars = GetFinished(attempts).GroupBy(attempt => attempt.SongIndex)
                        .Sum(song => song.Max(attempt => attempt.Stars)),
                    // Not known any more
                    RetriesUsed = int.MaxValue,
                    StrikesUsed = int.MaxValue,
                });
            }

            return results;
        }

        private static ChallengeResult CreateResult(ChallengeProgress progress, Difficulty difficulty, DateTime date) => new()
        {
            Date = date,
            Difficulty = difficulty,
            Stars = progress.Stars,
            RetriesUsed = progress.RetriesUsed,
            StrikesUsed = progress.StrikesUsed,
        };

        /// <summary>The lowest of the best difficulties each song was finished on.</summary>
        private static Difficulty GetLowestDifficulty(IEnumerable<ChallengeAttempt> attempts) => GetFinished(attempts)
            .GroupBy(attempt => attempt.SongIndex)
            .Select(song => song.Max(attempt => attempt.Difficulty))
            .DefaultIfEmpty(Difficulty.Beginner)
            .Min();

        private static IEnumerable<ChallengeAttempt> GetFinished(IEnumerable<ChallengeAttempt> attempts) =>
            attempts.Where(attempt => attempt.Result == ChallengeAttemptResult.Finished);

        private static void AddChallenge(ChallengeResult result, string id, Challenge challenge)
        {
            var start = challenge?.Start ?? result.Date;
            result.ChallengeId = id;
            if (challenge != null)
            {
                result.Name = challenge.Name;
                result.Kind = challenge.Kind.ToString();
                result.Type = challenge.Type;
                result.OneShot = challenge.Limits.OneShot;
            }
            else
            {
                // All that is left is the id, such as "daily-2026-12-24"
                int split = id.IndexOf('-');
                if (split > 0 && DateTime.TryParseExact(id[(split + 1)..], "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var date))
                {
                    start = date;
                    result.Kind = id[..split] switch
                    {
                        "daily"  => nameof(ChallengeKind.Daily),
                        "weekly" => nameof(ChallengeKind.Weekly),
                        _        => nameof(ChallengeKind.Long),
                    };
                }
            }

            result.Week = start.Date.AddDays(-(((int) start.DayOfWeek + 6) % 7));
        }
    }
}
