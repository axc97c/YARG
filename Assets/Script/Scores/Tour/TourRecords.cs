using System;
using SQLite;

namespace YARG.Scores
{
    /// <summary>One run of a tour. Saved after each step, so it can be continued later.</summary>
    [Table("TourRuns")]
    public class TourRunRecord
    {
        [PrimaryKey][AutoIncrement]
        public int Id { get; set; }

        [Indexed]
        public Guid     PlayerId  { get; set; }
        public string   TourId    { get; set; }
        public DateTime StartedAt { get; set; }
        /// <summary>Null while the run can still be continued.</summary>
        public DateTime? EndedAt  { get; set; }

        /// <summary>A <see cref="YARG.Tour.TourRun"/> as JSON.</summary>
        public string Data { get; set; }
    }

    /// <summary>What a player keeps between runs.</summary>
    [Table("TourProfiles")]
    public class TourProfileRecord
    {
        [PrimaryKey]
        public Guid   PlayerId { get; set; }
        /// <summary>A <see cref="YARG.Tour.TourProfile"/> as JSON.</summary>
        public string Data     { get; set; }
    }
}
