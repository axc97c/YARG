using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using YARG.Core;
using YARG.Core.Song;

namespace YARG.Challenges
{
    public enum ChallengeKind
    {
        Daily,
        Weekly,
        Long,
    }

    /// <summary>
    /// One file in the library's "Data/challenges" folder. Files hold everything needed to list and play their
    /// challenges, with no paths outside the library, so they can come from anywhere (such as a website).
    /// </summary>
    public class ChallengePack
    {
        /// <summary>The newest file layout this version of the game understands.</summary>
        public const int CURRENT_FORMAT = 2;

        public int             Format;
        public List<Challenge> Challenges = new();
    }

    public class Challenge
    {
        /// <summary>Saved progress refers to this, so it must never change or be reused.</summary>
        public string        Id;
        public ChallengeKind Kind;
        /// <summary>The name of the challenge type, such as "Marathon". Display only; the limits decide the rules.</summary>
        public string        Type;
        public string        Name;
        public string        Description;

        /// <summary>First and last day the challenge is live, in the player's own time zone.</summary>
        public DateTime Start;
        public DateTime End;

        public ChallengeLimits     Limits = new();
        public List<ChallengeSong> Songs  = new();
        /// <summary>The checklist <see cref="ChallengeLimits.Goals"/> refers to.</summary>
        public List<ChallengeGoal> Goals  = new();

        /// <summary>One song that gets faster: every entry in <see cref="Songs"/> is a step with its own speed.</summary>
        [JsonIgnore]
        public bool IsSpeedLadder => Songs.Count > 0 && Songs.All(song => song.Speed != null);

        /// <summary>The songs come back with a higher target, so every entry in <see cref="Songs"/> is a round.</summary>
        [JsonIgnore]
        public bool HasRounds => Songs.Any(song => song.Accuracy != null || song.MinStars != null);

        [JsonIgnore]
        public bool IsPlayable => Songs.Count > 0 && Songs.All(song => song.Entry != null);

        /// <summary>Challenges stay hidden until their first day.</summary>
        public bool HasStarted(DateTime now) => now.Date >= Start.Date;

        /// <summary>The accuracy a song needs to count as passed, 0-100; null for none.</summary>
        public float? GetAccuracy(int song) => Songs[song].Accuracy ?? Limits.Accuracy;

        /// <summary>The stars a song needs to count as passed; null for none.</summary>
        public int? GetMinStars(int song) => Songs[song].MinStars ?? Limits.MinStars;

        public bool IsLive(DateTime now) => HasStarted(now) && now.Date <= End.Date;
    }

    /// <summary>
    /// The targets and restrictions of one challenge. Unset values don't apply. Without <see cref="Run"/>, songs
    /// can be played in any order and as often as wanted, and the best result of each counts.
    /// </summary>
    public class ChallengeLimits
    {
        /// <summary>Songs are played as one attempt that can end early and start over.</summary>
        public bool Run;

        /// <summary>Total stars needed.</summary>
        public int? Stars;
        /// <summary>Number of songs that need 5 stars.</summary>
        public int? FiveStarSongs;
        /// <summary>Number of <see cref="Challenge.Goals"/> needed.</summary>
        public int? Goals;

        /// <summary>Runs: accuracy each song needs, 0-100.</summary>
        public float? Accuracy;
        /// <summary>Runs: stars each song needs, 1-5.</summary>
        public int? MinStars;
        /// <summary>Runs: songs that don't pass are skipped, and this many of them end the run.</summary>
        public int? Strikes;
        /// <summary>Runs: how many times a song that doesn't pass can be played again before the run ends.</summary>
        public int? Retries;
        /// <summary>Runs: shared number of misses, as a percentage of the notes in all the songs.</summary>
        public float? MissPercent;
        /// <summary>Runs: minutes of playing time. Songs can be picked in any order, once each.</summary>
        public float? Minutes;
        public bool   NoStarPower;
        /// <summary>Runs: each song starts with the crowd meter where the last one left it.</summary>
        public bool   SharedMeter;
        /// <summary>Runs: there is only ever one.</summary>
        public bool   OneShot;
    }

    /// <summary>One line of a checklist. Unset targets don't apply; without any, finishing the song is enough.</summary>
    public class ChallengeGoal
    {
        public string Text;

        /// <summary>The songs that fit, as indexes into <see cref="Challenge.Songs"/>; null for any of them.</summary>
        public List<int> Songs;

        public int?   Stars;
        /// <summary>0-100.</summary>
        public float? Accuracy;
        /// <summary>Notes in a row.</summary>
        public int?   Streak;
        /// <summary>Song speed, where 1.1 is 110%.</summary>
        public float? Speed;
        /// <summary>The player has no earlier score on the song.</summary>
        public bool   NewSong;
        /// <summary>Higher than the player's earlier best score on the song.</summary>
        public bool   BeatBest;
    }

    public class ChallengeSong
    {
        /// <summary>Path inside the song folder, with forward slashes.</summary>
        public string Path;

        // Together these identify one version of a song, for when it isn't at that path.
        public string Artist;
        public string Title;
        public string Charter;
        /// <summary>The song's source tag, such as "gh3dlc".</summary>
        public string Source;

        /// <summary>The name of the game the song is from.</summary>
        public string Game;

        /// <summary>The speed it has to be played at, where 1.1 is 110%; null for the usual choice.</summary>
        public float? Speed;

        // Instead of the limits with the same names, for songs that come back with a higher target.
        public float? Accuracy;
        public int?   MinStars;

        /// <summary>Runs: played one difficulty above the one the run started on.</summary>
        public bool Harder;

        /// <summary>Guitar notes (or chords) per difficulty. Only needed with <see cref="ChallengeLimits.MissPercent"/>.</summary>
        public Dictionary<Difficulty, int> Notes;

        /// <summary>The matching song in the library; null if it is missing.</summary>
        [JsonIgnore]
        public SongEntry Entry;
    }
}
