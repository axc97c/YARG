using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core;
using YARG.Scores;

namespace YARG.Challenges
{
    /// <summary>
    /// How far a list of attempts gets in a challenge: every attempt for an open challenge, or those of one run.
    /// </summary>
    public class ChallengeProgress
    {
        // Percentages are stored as fractions, where a value like 0.9 is not exact.
        private const float ACCURACY_TOLERANCE = 0.0001f;

        /// <summary>Best stars (0-5) per song; null if the song hasn't been passed.</summary>
        public int?[] SongStars { get; }

        /// <summary>The attempt that got those stars per song, on the highest difficulty if there are more; null like them.</summary>
        public ChallengeAttempt[] BestAttempts { get; }

        /// <summary>The lowest difficulty among <see cref="BestAttempts"/>; null if no song has been passed.</summary>
        public Difficulty? LowestDifficulty => BestAttempts.Min(attempt => attempt?.Difficulty);

        /// <summary>The song to play next: in a run the only one allowed, unless it is timed. -1 when there is none.</summary>
        public int NextSong { get; private set; }

        /// <summary>The song of the latest attempt; -1 before the first.</summary>
        public int LastSong { get; private set; } = -1;

        /// <summary>The latest attempt reached what its song needs.</summary>
        public bool LastPassed { get; private set; }

        public int Stars         => SongStars.Sum(stars => stars ?? 0);
        public int FiveStarSongs => SongStars.Count(stars => stars == 5);

        public int    StrikesUsed   { get; private set; }
        public int    RetriesUsed   { get; private set; }
        public int    Misses        { get; private set; }
        public double SecondsPlayed { get; private set; }

        /// <summary>The crowd meter after the latest attempt, 0-1; null before the first.</summary>
        public float? Meter { get; private set; }

        /// <summary>Which of the challenge's goals are done.</summary>
        public bool[] GoalsDone { get; }

        /// <summary>How many goals the latest attempt was the first to reach.</summary>
        public int NewGoals { get; private set; }

        public int GoalCount => GoalsDone.Count(done => done);

        /// <summary>The run is over, won or lost. Open challenges never end.</summary>
        public bool Ended { get; private set; }

        /// <summary>The challenge's goal has been reached.</summary>
        public bool GoalMet { get; private set; }

        private ChallengeProgress(int songCount, int goalCount)
        {
            SongStars = new int?[songCount];
            BestAttempts = new ChallengeAttempt[songCount];
            GoalsDone = new bool[goalCount];
        }

        public static ChallengeProgress Evaluate(Challenge challenge, IEnumerable<ChallengeAttempt> attempts)
        {
            var limits = challenge.Limits;
            int count = challenge.Songs.Count;
            var progress = new ChallengeProgress(count, challenge.Goals.Count);

            foreach (var attempt in attempts.OrderBy(attempt => attempt.StartedAt).ThenBy(attempt => attempt.Id))
            {
                int song = attempt.SongIndex;
                if (song < 0 || song >= count)
                {
                    continue;
                }

                bool isOrdered = limits.Run && limits.Minutes == null;
                // The same run went on in two copies of the game before they synced. Only one of them can count.
                if (isOrdered && (progress.Ended || song != progress.NextSong))
                {
                    continue;
                }

                progress.LastSong = song;
                bool passed = attempt.Result == ChallengeAttemptResult.Finished &&
                    HasAccuracy(attempt, challenge.GetAccuracy(song)) && attempt.Stars >= (challenge.GetMinStars(song) ?? 0);
                progress.LastPassed = passed;
                progress.Misses += attempt.NotesMissed;
                progress.SecondsPlayed += attempt.Seconds;
                progress.Meter = attempt.Meter;
                progress.TickGoals(challenge, attempt);
                if (passed)
                {
                    progress.SongStars[song] = Math.Max(progress.SongStars[song] ?? 0, attempt.Stars);
                    var best = progress.BestAttempts[song];
                    if (best == null || (attempt.Stars, attempt.Difficulty).CompareTo((best.Stars, best.Difficulty)) > 0)
                    {
                        progress.BestAttempts[song] = attempt;
                    }
                }

                if (isOrdered)
                {
                    progress.StepRun(limits, passed);
                    if (GetMissBudget(challenge, attempt.Difficulty) is { } budget && progress.Misses > budget)
                    {
                        progress.Ended = true;
                    }
                }
            }

            bool targetsMet = progress.Stars >= (limits.Stars ?? 0) &&
                progress.FiveStarSongs >= (limits.FiveStarSongs ?? 0) &&
                progress.GoalCount >= (limits.Goals ?? 0);

            if (!limits.Run || limits.Minutes != null)
            {
                progress.NextSong = Array.FindIndex(progress.SongStars, stars => stars == null);
                progress.GoalMet = targetsMet && (limits.Stars != null || limits.FiveStarSongs != null ||
                    limits.Goals != null || progress.NextSong < 0);
                progress.Ended = limits.Minutes != null &&
                    (progress.SecondsPlayed >= limits.Minutes * 60 || progress.NextSong < 0);
            }
            else if (!progress.Ended && progress.NextSong >= count)
            {
                progress.Ended = true;
                progress.GoalMet = targetsMet;
            }

            if (progress.Ended)
            {
                progress.NextSong = -1;
            }

            return progress;
        }

        private static bool HasAccuracy(ChallengeAttempt attempt, float? accuracy) =>
            accuracy == null || attempt.Percent * 100 >= accuracy - ACCURACY_TOLERANCE * 100;

        /// <summary>One attempt can reach any number of goals.</summary>
        private void TickGoals(Challenge challenge, ChallengeAttempt attempt)
        {
            NewGoals = 0;
            for (int i = 0; i < GoalsDone.Length; i++)
            {
                if (!GoalsDone[i] && IsReached(challenge.Goals[i], attempt))
                {
                    GoalsDone[i] = true;
                    NewGoals++;
                }
            }
        }

        private static bool IsReached(ChallengeGoal goal, ChallengeAttempt attempt) =>
            attempt.Result == ChallengeAttemptResult.Finished &&
            (goal.Songs == null || goal.Songs.Contains(attempt.SongIndex)) &&
            attempt.Stars >= (goal.Stars ?? 0) &&
            HasAccuracy(attempt, goal.Accuracy) &&
            attempt.Streak >= (goal.Streak ?? 0) &&
            // Speeds are stored as fractions too
            attempt.Speed >= (goal.Speed ?? 0) - ACCURACY_TOLERANCE &&
            (!goal.NewSong || attempt.PreviousBest == null) &&
            (!goal.BeatBest || attempt.Score > attempt.PreviousBest);

        /// <summary>Moves a run in listed order on after one attempt.</summary>
        private void StepRun(ChallengeLimits limits, bool passed)
        {
            if (passed)
            {
                NextSong++;
            }
            else if (limits.Strikes != null)
            {
                StrikesUsed++;
                NextSong++;
                Ended |= StrikesUsed >= limits.Strikes;
            }
            else if (RetriesUsed < (limits.Retries ?? 0))
            {
                RetriesUsed++;
            }
            else
            {
                Ended = true;
            }
        }

        /// <summary>The number of misses a run allows on <paramref name="difficulty"/>; null when it has no such limit.</summary>
        public static int? GetMissBudget(Challenge challenge, Difficulty difficulty)
        {
            if (challenge.Limits.MissPercent is not { } percent)
            {
                return null;
            }

            int notes = challenge.Songs.Sum(song =>
                song.Notes != null && song.Notes.TryGetValue(difficulty, out int amount) ? amount : 0);
            return (int) Math.Round(notes * percent / 100, MidpointRounding.AwayFromZero);
        }
    }
}
