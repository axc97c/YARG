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

        /// <summary>The song to play next: in a run the only one allowed, unless it is timed. -1 when there is none.</summary>
        public int NextSong { get; private set; }

        /// <summary>The song of the latest attempt; -1 before the first.</summary>
        public int LastSong { get; private set; } = -1;

        public int Stars         => SongStars.Sum(stars => stars ?? 0);
        public int FiveStarSongs => SongStars.Count(stars => stars == 5);

        public int    StrikesUsed   { get; private set; }
        public int    RetriesUsed   { get; private set; }
        public int    Misses        { get; private set; }
        public double SecondsPlayed { get; private set; }

        /// <summary>The run is over, won or lost. Open challenges never end.</summary>
        public bool Ended { get; private set; }

        /// <summary>The challenge's goal has been reached.</summary>
        public bool GoalMet { get; private set; }

        private ChallengeProgress(int songCount)
        {
            SongStars = new int?[songCount];
        }

        public static ChallengeProgress Evaluate(Challenge challenge, IEnumerable<ChallengeAttempt> attempts)
        {
            var limits = challenge.Limits;
            int count = challenge.Songs.Count;
            var progress = new ChallengeProgress(count);

            foreach (var attempt in attempts.OrderBy(attempt => attempt.Id))
            {
                int song = attempt.SongIndex;
                if (song < 0 || song >= count)
                {
                    continue;
                }

                progress.LastSong = song;
                bool passed = attempt.Result == ChallengeAttemptResult.Finished &&
                    (limits.Accuracy == null || attempt.Percent * 100 >= limits.Accuracy - ACCURACY_TOLERANCE * 100);
                progress.Misses += attempt.NotesMissed;
                progress.SecondsPlayed += attempt.Seconds;
                if (passed)
                {
                    progress.SongStars[song] = Math.Max(progress.SongStars[song] ?? 0, attempt.Stars);
                }

                if (limits.Run && limits.Minutes == null)
                {
                    progress.StepRun(limits, passed);
                    if (GetMissBudget(challenge, attempt.Difficulty) is { } budget && progress.Misses > budget)
                    {
                        progress.Ended = true;
                    }
                }
            }

            bool starsMet = progress.Stars >= (limits.Stars ?? 0) &&
                progress.FiveStarSongs >= (limits.FiveStarSongs ?? 0);

            if (!limits.Run || limits.Minutes != null)
            {
                progress.NextSong = Array.FindIndex(progress.SongStars, stars => stars == null);
                progress.GoalMet = starsMet && (limits.Stars != null || limits.FiveStarSongs != null || progress.NextSong < 0);
                progress.Ended = limits.Minutes != null &&
                    (progress.SecondsPlayed >= limits.Minutes * 60 || progress.NextSong < 0);
            }
            else if (!progress.Ended && progress.NextSong >= count)
            {
                progress.Ended = true;
                progress.GoalMet = starsMet;
            }

            if (progress.Ended)
            {
                progress.NextSong = -1;
            }

            return progress;
        }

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
