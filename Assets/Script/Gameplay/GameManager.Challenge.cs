using System;
using YARG.Challenges;
using YARG.Gameplay.HUD;
using YARG.Gameplay.Player;
using YARG.Scores;
using YARG.Settings;

namespace YARG.Gameplay
{
    public partial class GameManager
    {
        /// <summary>
        /// The challenge this song is played for; null in practice and replays, which don't count. Kept here because
        /// the global state has already moved on when the scene is torn down.
        /// </summary>
        public ChallengeContext Challenge { get; private set; }

        /// <summary>Progress in the challenge or run without the current song.</summary>
        public ChallengeProgress ChallengeProgressBefore { get; private set; }

        /// <summary>The no fail setting as it applies to the current song: challenges and tours can always be failed.</summary>
        public static NoFailMode NoFail =>
            GlobalVariables.State.CurrentChallenge == null && GlobalVariables.State.CurrentTour == null
            ? SettingsManager.Settings.NoFail.Value
            : NoFailMode.Off;

        /// <summary>The player whose result counts for the challenge.</summary>
        public BasePlayer ChallengePlayer { get; private set; }

        private bool _attemptOpen;

        private void LoadChallengeProgress()
        {
            // Before a run's first song, the latest saved run is an older one.
            var challenge = Challenge.Challenge;
            ChallengeProgressBefore = challenge.Limits.Run && Challenge.RunId == 0
                ? ChallengeProgress.Evaluate(challenge, Array.Empty<ChallengeAttempt>())
                : ChallengeTracker.GetStatus(challenge, ChallengeContext.Player.Profile.Id).Progress;
        }

        /// <summary>Saves that the song has started, which from here on counts as an attempt.</summary>
        private void BeginChallengeAttempt()
        {
            ChallengePlayer = _players.Find(player => player.Player == ChallengeContext.Player);
            ChallengeTracker.BeginAttempt(Challenge, ChallengePlayer.Player.Profile);
            _attemptOpen = true;
        }

        /// <summary>
        /// Saves how far the attempt got. Left as <see cref="ChallengeAttemptResult.Started"/> it counts as quit. Does
        /// nothing once the attempt has another result.
        /// </summary>
        private void SaveChallengeAttempt(ChallengeAttemptResult result = ChallengeAttemptResult.Started)
        {
            if (!_attemptOpen)
            {
                return;
            }

            ChallengeTracker.UpdateAttempt(Challenge, attempt =>
            {
                var stats = ChallengePlayer.BaseStats;
                attempt.Result = result;
                attempt.Seconds = Math.Clamp(SongTime, 0, SongLength);
                attempt.Score = ChallengePlayer.Score;
                // Gold stars are the sixth.
                attempt.Stars = Math.Min((int) ChallengePlayer.Stars, 5);
                attempt.Percent = stats.Percent;
                attempt.Streak = stats.MaxCombo;
                // Already gone when the scene is torn down, which only happens to attempts that don't count
                attempt.Meter = ChallengePlayer.EngineContainer?.Happiness ?? 0f;
                attempt.NotesHit = stats.NotesHit;
                attempt.NotesMissed = result == ChallengeAttemptResult.Finished
                    ? stats.NotesMissed
                    : ChallengePlayer.MissedSoFar;
            });
        }

        /// <summary>The state of the challenge if the current song is left now.</summary>
        public ChallengeStatus GetChallengeStatus()
        {
            // Playing time counts in timed runs.
            SaveChallengeAttempt();
            return ChallengeTracker.GetStatus(Challenge.Challenge, ChallengePlayer.Player.Profile.Id);
        }

        private void OnApplicationQuit()
        {
            // The score database is closed before this object is destroyed.
            SaveChallengeAttempt();
            _attemptOpen = false;
            // Loading a run that was being played already counts the song as failed
            _tourSongOpen = false;
        }
    }
}
