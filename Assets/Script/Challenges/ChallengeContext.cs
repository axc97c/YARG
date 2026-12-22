using System.Linq;
using YARG.Player;
using YARG.Scores;

namespace YARG.Challenges
{
    /// <summary>
    /// The challenge song being played. Carried from the challenge page through gameplay to the score screen, like
    /// <see cref="YARG.Career.CareerContext"/>.
    /// </summary>
    public class ChallengeContext
    {
        public Challenge Challenge;
        public int       SongIndex;

        public ChallengeSong Song => Challenge.Songs[SongIndex];

        /// <summary>The run being continued. 0 for an open challenge, or a run whose first song hasn't started yet.</summary>
        public int RunId;

        /// <summary>The attempt at this song, set once it starts.</summary>
        public int AttemptId;

        /// <summary>Challenges are played alone: this is the player progress is saved for; null if nobody has joined.</summary>
        public static YargPlayer Player => PlayerContainer.Players.FirstOrDefault(player => !player.Profile.IsBot);

        /// <summary>
        /// Starts a song of a run that is under way. This skips the difficulty select screen, because a run keeps
        /// the instrument and difficulty of its first song.
        /// </summary>
        public static void ContinueRun(Challenge challenge, ChallengeRun run, int songIndex)
        {
            var active = Player;
            foreach (var player in PlayerContainer.Players)
            {
                player.SittingOut = player != active;
            }

            active.Profile.CurrentInstrument = run.Instrument;
            active.Profile.CurrentDifficulty = challenge.Songs[songIndex].Harder ? run.Difficulty + 1 : run.Difficulty;

            GlobalVariables.State.SongSpeed = challenge.Songs[songIndex].Speed ?? 1f;
            GlobalVariables.State.SetPlaybackSong(challenge.Songs[songIndex].Entry, challenge: new ChallengeContext
            {
                Challenge = challenge,
                SongIndex = songIndex,
                RunId = run.Id,
            });
            GlobalVariables.Instance.LoadScene(SceneIndex.Gameplay);
        }
    }
}
