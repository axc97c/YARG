using YARG.Career;
using YARG.Challenges;
using YARG.Core.Replays;
using YARG.Core.Song;
using YARG.Menu.ScoreScreen;
using YARG.Replays;

namespace YARG
{
    public struct PersistentState
    {
        public static PersistentState Default => new()
        {
            SongSpeed = 1f,
        };

        public SongEntry   CurrentSong;
#nullable enable
        public ReplayInfo? CurrentReplay;
#nullable disable

        public ScoreScreenStats? ScoreScreenStats;

        public float SongSpeed;

        // Non-null when the current song was started from a career (see CareerContext).
        public CareerContext CurrentCareer;

        // Non-null when the current song was started from a challenge.
        public ChallengeContext CurrentChallenge;

        public          bool    IsPractice;
        public readonly bool    IsReplay => CurrentReplay is not null;
        public          bool    PlayingWithReplay;
        public          double? SavedInputTime;
        public          bool    CrowdSfxVenueOverride;

        /// <summary>
        /// Selects the song to play. Clears CurrentCareer and CurrentChallenge when called from outside them, avoiding
        /// possible leakage
        /// </summary>
        public void SetPlaybackSong(SongEntry song, CareerContext career = null, ChallengeContext challenge = null)
        {
            CurrentSong = song;
            CurrentCareer = career;
            CurrentChallenge = challenge;
        }
    }
}