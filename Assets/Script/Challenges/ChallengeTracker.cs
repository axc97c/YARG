using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core;
using YARG.Core.Game;
using YARG.Scores;

namespace YARG.Challenges
{
    /// <summary>One player's standing in one challenge.</summary>
    public class ChallengeStatus
    {
        /// <summary>Progress over all attempts, or for a run challenge over the latest run.</summary>
        public ChallengeProgress Progress;
        /// <summary>The run being played or last played; null for open challenges and before the first run.</summary>
        public ChallengeRun Run;
        /// <summary>The number of runs, or of songs started in an open challenge.</summary>
        public int Attempts;
        public DateTime? CompletedAt;
        /// <summary>
        /// The lowest difficulty any song of the completed challenge was done on, by the best run that completed it; null
        /// if it isn't completed.
        /// </summary>
        public Difficulty? CompletedOn;

        /// <summary>A run is under way and can be continued.</summary>
        public bool CanContinue => Run != null && !Progress.Ended;

        /// <summary>The only run <paramref name="challenge"/> allows is over.</summary>
        public bool IsUsedUp(Challenge challenge) => challenge.Limits.OneShot && Run != null && Progress.Ended;
    }

    /// <summary>Reads and saves challenge progress. Only results of songs started from a challenge end up here.</summary>
    public static class ChallengeTracker
    {
        private static ChallengeDatabase Database => ScoreContainer.Challenges;

        /// <summary>The challenge completed for the first time by the last song, until its page has congratulated.</summary>
        public static Challenge JustCompleted { get; set; }

        public static int CountCompleted(Guid playerId) => Database.GetCompletions(playerId).Count;

        public static ChallengeStatus GetStatus(Challenge challenge, Guid playerId) => CreateStatus(challenge,
            Database.GetAttempts(playerId, challenge.Id), Database.GetRuns(playerId, challenge.Id),
            Database.GetCompletions(playerId).Find(completion => completion.ChallengeId == challenge.Id));

        /// <summary>The status of every challenge by id, read in one go for the list page.</summary>
        public static Dictionary<string, ChallengeStatus> GetAllStatuses(Guid playerId)
        {
            var attempts = Database.GetAttempts(playerId).ToLookup(attempt => attempt.ChallengeId);
            var runs = Database.GetRuns(playerId).ToLookup(run => run.ChallengeId);
            var completions = Database.GetCompletions(playerId).ToLookup(completion => completion.ChallengeId);
            return ChallengeContainer.Challenges.ToDictionary(challenge => challenge.Id, challenge => CreateStatus(challenge,
                attempts[challenge.Id].ToList(), runs[challenge.Id].ToList(), completions[challenge.Id].FirstOrDefault()));
        }

        private static ChallengeStatus CreateStatus(Challenge challenge, List<ChallengeAttempt> attempts,
            List<ChallengeRun> runs, ChallengeCompletion completion)
        {
            ChallengeRun run = null;
            var progress = ChallengeProgress.Evaluate(challenge, challenge.Limits.Run ? Enumerable.Empty<ChallengeAttempt>() : attempts);
            var completedOn = progress.LowestDifficulty;
            if (challenge.Limits.Run && runs.Count > 0)
            {
                // Two copies of the game can each have started a run before they synced, so the last one to start isn't
                // always the one that is played. When only one is allowed, the other can still be finished.
                var played = attempts.ToLookup(attempt => attempt.RunId);
                var latest = runs.OrderByDescending(other => played[other.Id].Select(attempt => attempt.StartedAt)
                        .Append(other.StartedAt).Max())
                    .Select(other => (Run: other, Progress: ChallengeProgress.Evaluate(challenge, played[other.Id]))).ToList();
                bool isLost = latest[0].Progress.Ended && !latest[0].Progress.GoalMet;
                int index = challenge.Limits.OneShot && isLost ? latest.FindIndex(other => !other.Progress.Ended) : 0;
                (run, progress) = latest[Math.Max(index, 0)];
                completedOn = latest.Where(other => other.Progress.GoalMet).Max(other => other.Progress.LowestDifficulty);
            }

            return new ChallengeStatus
            {
                Progress = progress,
                Run = run,
                Attempts = challenge.Limits.Run ? runs.Count : attempts.Count,
                CompletedAt = completion?.CompletedAt,
                CompletedOn = completion == null ? null : completedOn,
            };
        }

        /// <summary>
        /// Completes the challenges whose goal was reached by songs from two copies of the game together. Nobody played the
        /// last one of them here, so <see cref="UpdateAttempt"/> doesn't do it.
        /// </summary>
        public static void CompleteSynced(IEnumerable<Guid> playerIds)
        {
            foreach (var playerId in playerIds)
            {
                foreach (var (challengeId, status) in GetAllStatuses(playerId))
                {
                    if (status.Progress.GoalMet && status.CompletedAt == null)
                    {
                        Database.Insert(new ChallengeCompletion
                        {
                            ChallengeId = challengeId,
                            PlayerId = playerId,
                            CompletedAt = DateTime.Now,
                        });
                    }
                }
            }
        }

        /// <summary>
        /// Saves that the song in <paramref name="context"/> has started, beginning a run if it needs one. The
        /// attempt counts as quit unless <see cref="UpdateAttempt"/> gives it a result.
        /// </summary>
        public static void BeginAttempt(ChallengeContext context, YargProfile profile)
        {
            if (context.Challenge.Limits.Run && context.RunId == 0)
            {
                var run = new ChallengeRun
                {
                    ChallengeId = context.Challenge.Id,
                    PlayerId = profile.Id,
                    StartedAt = DateTime.Now,
                    Instrument = profile.CurrentInstrument,
                    Difficulty = profile.CurrentDifficulty,
                };
                Database.Insert(run);
                context.RunId = run.Id;
            }

            var attempt = new ChallengeAttempt
            {
                ChallengeId = context.Challenge.Id,
                PlayerId = profile.Id,
                RunId = context.RunId,
                SongIndex = context.SongIndex,
                StartedAt = DateTime.Now,
                Instrument = profile.CurrentInstrument,
                Difficulty = profile.CurrentDifficulty,
                Speed = GlobalVariables.State.SongSpeed,
                PreviousBest = ScoreContainer.GetHighScore(context.Song.Entry.Hash, profile.Id,
                    profile.CurrentInstrument, false)?.Score,
            };
            Database.Insert(attempt);
            context.AttemptId = attempt.Id;
        }

        /// <summary>
        /// Saves how the current attempt went, as filled in by <paramref name="update"/>, and the completion if it
        /// reaches the challenge's goal. Does nothing once the attempt has a result.
        /// </summary>
        public static void UpdateAttempt(ChallengeContext context, Action<ChallengeAttempt> update)
        {
            var attempt = Database.GetAttempt(context.AttemptId);
            if (attempt == null || attempt.Result != ChallengeAttemptResult.Started)
            {
                return;
            }

            update(attempt);
            Database.Update(attempt);

            var status = GetStatus(context.Challenge, attempt.PlayerId);
            if (status.Progress.GoalMet && status.CompletedAt == null)
            {
                Database.Insert(new ChallengeCompletion
                {
                    ChallengeId = context.Challenge.Id,
                    PlayerId = attempt.PlayerId,
                    CompletedAt = DateTime.Now,
                });
                JustCompleted = context.Challenge;
            }
        }
    }
}
