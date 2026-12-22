using System;
using SQLite;
using YARG.Core;

namespace YARG.Scores
{
    public enum ChallengeAttemptResult
    {
        /// <summary>Not completed. An attempt left like this was quit, restarted or cut short by a crash.</summary>
        Started,
        Finished,
        Failed,
    }

    /// <summary>One attempt at one song of a challenge, saved from the moment the song starts.</summary>
    [Table("ChallengeAttempts")]
    public class ChallengeAttempt
    {
        [PrimaryKey][AutoIncrement]
        public int Id { get; set; }

        [Indexed]
        public string ChallengeId { get; set; }
        public Guid   PlayerId    { get; set; }
        /// <summary>The <see cref="ChallengeRun"/> this is part of; 0 in an open challenge.</summary>
        public int    RunId       { get; set; }
        public int    SongIndex   { get; set; }

        public DateTime   StartedAt  { get; set; }
        public Instrument Instrument { get; set; }
        public Difficulty Difficulty { get; set; }

        public ChallengeAttemptResult Result { get; set; }

        /// <summary>Song time played, in seconds.</summary>
        public double Seconds     { get; set; }
        public int    Score       { get; set; }
        /// <summary>0-5.</summary>
        public int    Stars       { get; set; }
        /// <summary>Accuracy as a fraction, 0-1.</summary>
        public float  Percent     { get; set; }
        public int    NotesHit    { get; set; }
        public int    NotesMissed { get; set; }
        /// <summary>The longest note streak.</summary>
        public int    Streak      { get; set; }
        /// <summary>The song speed, where 1.1 is 110%.</summary>
        public float  Speed       { get; set; }
        /// <summary>The crowd meter at the end, 0-1.</summary>
        public float  Meter       { get; set; }
        /// <summary>The player's best score on this song and instrument before the attempt; null if there was none.</summary>
        public int?   PreviousBest { get; set; }
    }

    /// <summary>One go at a challenge that is played as a run.</summary>
    [Table("ChallengeRuns")]
    public class ChallengeRun
    {
        [PrimaryKey][AutoIncrement]
        public int Id { get; set; }

        [Indexed]
        public string ChallengeId { get; set; }
        public Guid   PlayerId    { get; set; }

        public DateTime   StartedAt  { get; set; }
        // Fixed for the whole run.
        public Instrument Instrument { get; set; }
        public Difficulty Difficulty { get; set; }
    }

    /// <summary>
    /// The first time a player completed a challenge. Stored rather than worked out, so changing a challenge's
    /// limits later never takes a completion away.
    /// </summary>
    [Table("ChallengeCompletions")]
    public class ChallengeCompletion
    {
        [PrimaryKey][AutoIncrement]
        public int Id { get; set; }

        [Indexed]
        public string   ChallengeId { get; set; }
        public Guid     PlayerId    { get; set; }
        public DateTime CompletedAt { get; set; }
    }
}
