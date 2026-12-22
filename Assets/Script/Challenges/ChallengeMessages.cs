using System;
using System.Collections.Generic;
using YARG.Core;
using YARG.Localization;

namespace YARG.Challenges
{
    /// <summary>What leaving a challenge song before its end costs.</summary>
    public enum ChallengeLeaveCost
    {
        None,
        Retry,
        Strike,
        Run,
    }

    /// <summary>
    /// What a challenge allows and says while one of its songs is played, and on the score screen after it.
    /// </summary>
    public static class ChallengeMessages
    {
        private const string KEY = "Gameplay.Challenge.";
        private const string PROGRESS_KEY = "Menu.Challenges.Progress.";
        private const string SEPARATOR = "  ·  ";

        /// <summary>The songs are played in the listed order, unlike in an open challenge or a timed run.</summary>
        public static bool IsOrdered(ChallengeLimits limits) => limits.Run && limits.Minutes == null;

        /// <param name="before">Progress without the current song.</param>
        /// <param name="after">Progress with the current song counted as left.</param>
        public static ChallengeLeaveCost GetLeaveCost(ChallengeProgress before, ChallengeProgress after)
        {
            // Leaving the last song can end a run that is won all the same.
            if (after.Ended && !after.GoalMet)
            {
                return ChallengeLeaveCost.Run;
            }

            if (after.StrikesUsed > before.StrikesUsed)
            {
                return ChallengeLeaveCost.Strike;
            }

            return after.RetriesUsed > before.RetriesUsed ? ChallengeLeaveCost.Retry : ChallengeLeaveCost.None;
        }

        /// <param name="after">Progress with the current attempt at the song counted.</param>
        public static bool CanRestart(Challenge challenge, int song, ChallengeProgress after) =>
            !after.Ended && (!IsOrdered(challenge.Limits) || after.NextSong == song);

        /// <summary>The lines shown during a song of a run.</summary>
        /// <param name="before">Progress without the current song.</param>
        /// <param name="misses">Notes missed so far in the current song.</param>
        /// <param name="seconds">Time played so far of the current song.</param>
        public static string GetSongStatus(Challenge challenge, int song, Difficulty difficulty,
            ChallengeProgress before, int misses, double seconds)
        {
            var limits = challenge.Limits;
            var lines = new List<string>
            {
                limits.Minutes is { } minutes
                    ? GetTimeLeft(minutes, before.SecondsPlayed + seconds)
                    : challenge.IsSpeedLadder
                        ? Localize.KeyFormat(KEY + "Speed", FormatSpeed(challenge.Songs[song]))
                        : Localize.KeyFormat(KEY + (challenge.HasRounds ? "Round" : "Song"), song + 1, challenge.Songs.Count),
            };

            if (challenge.Songs[song].Accuracy is { } accuracy)
            {
                lines.Add(Localize.KeyFormat(KEY + "AccuracyNeeded", accuracy));
            }

            if (challenge.GetMinStars(song) is { } minStars)
            {
                lines.Add(Localize.KeyFormat(KEY + "StarsNeeded", minStars));
            }

            if (limits.Strikes is { } strikes)
            {
                lines.Add(Localize.KeyFormat(KEY + "Strikes", before.StrikesUsed, strikes));
            }

            if (limits.Retries is { } retries)
            {
                lines.Add(Localize.KeyFormat(KEY + "RetriesLeft", retries - before.RetriesUsed));
            }

            if (ChallengeProgress.GetMissBudget(challenge, difficulty) is { } budget)
            {
                lines.Add(GetMissesLeft(budget - before.Misses - misses));
            }

            return string.Join("\n", lines);
        }

        /// <summary>How a song went for its challenge and where that leaves the player.</summary>
        /// <param name="status">The status with the song counted.</param>
        /// <param name="counted">False if the score was invalid, so the song counts as quit.</param>
        public static string GetOutcome(Challenge challenge, int song, ChallengeStatus status, bool counted)
        {
            var limits = challenge.Limits;
            var progress = status.Progress;
            var parts = new List<string>();
            if (!counted)
            {
                parts.Add(Localize.Key(KEY + "NotCounted"));
            }

            if (progress.NewGoals > 0)
            {
                parts.Add(progress.NewGoals == 1
                    ? Localize.Key(KEY + "NewGoals.One")
                    : Localize.KeyFormat(KEY + "NewGoals.Many", progress.NewGoals));
            }

            if (!limits.Run)
            {
                // Without targets of their own, all songs that are finished pass.
                if (counted && challenge.HasRounds && !progress.LastPassed)
                {
                    parts.Add(Localize.Key(KEY + "NotPassed"));
                }

                parts.Add(Localize.KeyFormat(KEY + (progress.GoalMet ? "Complete" : "Progress"),
                    GetGoalProgress(challenge, progress)));
                return string.Join(SEPARATOR, parts);
            }

            // An ordered run never returns to a song once it is passed.
            bool passed = progress.SongStars[song] != null;
            if (progress.GoalMet)
            {
                parts.Add(Localize.Key(KEY + "RunComplete"));
            }
            else if (progress.Ended)
            {
                parts.Add(Localize.Key(KEY + "RunOver"));
            }
            else if (passed)
            {
                parts.Add(Localize.Key(KEY + "Passed"));
            }
            else if (limits.Strikes == null)
            {
                parts.Add(Localize.Key(KEY + "NotPassed"));
            }

            if (limits.Minutes is { } minutes)
            {
                if (challenge.Songs.Count > 1)
                {
                    parts.Add(GetGoalProgress(challenge, progress));
                }

                parts.Add(GetTimeLeft(minutes, progress.SecondsPlayed));
                return string.Join(SEPARATOR, parts);
            }

            if (limits.Strikes is { } strikes)
            {
                parts.Add(Localize.KeyFormat(KEY + (passed ? "Strikes" : "Strike"), progress.StrikesUsed, strikes));
            }

            if (limits.Retries is { } retries && !progress.Ended)
            {
                parts.Add(Localize.KeyFormat(KEY + "RetriesLeft", retries - progress.RetriesUsed));
            }

            if (ChallengeProgress.GetMissBudget(challenge, status.Run.Difficulty) is { } budget)
            {
                parts.Add(GetMissesLeft(budget - progress.Misses));
            }

            if (limits.SharedMeter && !progress.Ended)
            {
                parts.Add(Localize.KeyFormat(KEY + "Meter", FormatMeter(progress)));
            }

            if (!progress.Ended)
            {
                parts.Add(challenge.IsSpeedLadder
                    ? Localize.KeyFormat(KEY + "SpeedNext", FormatSpeed(challenge.Songs[progress.NextSong]))
                    : Localize.KeyFormat(KEY + (challenge.HasRounds ? "RoundNext" : "SongNext"), progress.NextSong + 1, challenge.Songs.Count));
            }

            return string.Join(SEPARATOR, parts);
        }

        private static string GetGoalProgress(Challenge challenge, ChallengeProgress progress)
        {
            var limits = challenge.Limits;
            if (limits.Stars is { } stars)
            {
                return Localize.KeyFormat(PROGRESS_KEY + "Stars", progress.Stars, stars);
            }

            if (limits.Goals is { } goals)
            {
                return Localize.KeyFormat(PROGRESS_KEY + "Goals", progress.GoalCount, goals);
            }

            return limits.FiveStarSongs is { } songs
                ? Localize.KeyFormat(PROGRESS_KEY + "FiveStarSongs", progress.FiveStarSongs, songs)
                : Localize.KeyFormat(PROGRESS_KEY + (challenge.HasRounds ? "RoundsDone" : "SongsDone"),
                    Array.FindAll(progress.SongStars, best => best != null).Length, challenge.Songs.Count);
        }

        private static string GetTimeLeft(float minutes, double secondsPlayed) =>
            Localize.KeyFormat(KEY + "TimeLeft", FormatTimeLeft(minutes, secondsPlayed));

        public static string FormatTimeLeft(float minutes, double secondsPlayed)
        {
            // Rounded up, so that 0:00 means the time really is over.
            int left = (int) Math.Ceiling(Math.Max(0, minutes * 60 - secondsPlayed));
            return $"{left / 60}:{left % 60:00}";
        }

        /// <summary>The speed of one step of a speed ladder, such as "105%".</summary>
        public static string FormatSpeed(ChallengeSong song) => $"{Math.Round(song.Speed.GetValueOrDefault(1f) * 100)}%";

        /// <summary>What sets this entry apart from others with the same song; empty if nothing does.</summary>
        public static string GetVariant(ChallengeSong song)
        {
            var parts = new List<string>();
            if (song.Speed != null)
            {
                parts.Add(FormatSpeed(song));
            }

            if (song.Accuracy is { } accuracy)
            {
                parts.Add(Localize.KeyFormat(KEY + "Variant.Accuracy", accuracy));
            }

            if (song.MinStars is { } stars)
            {
                parts.Add(Localize.KeyFormat(KEY + "Variant.Stars", stars));
            }

            if (song.Harder)
            {
                parts.Add(Localize.Key(KEY + "Variant.Harder"));
            }

            return string.Join(", ", parts);
        }

        /// <summary>The crowd meter the next song starts with. Rounded up, because an empty one ends the run.</summary>
        public static string FormatMeter(ChallengeProgress progress) =>
            $"{Math.Ceiling(progress.Meter.GetValueOrDefault() * 100)}%";

        private static string GetMissesLeft(int left)
        {
            string text = Localize.KeyFormat(KEY + "MissesLeft", left);
            return left > 0 ? text : $"<color=#FF5050>{text}</color>";
        }
    }
}
