using SQLite;
using YARG.Song;

namespace YARG.Scores
{
    /// <summary>
    /// The style and model a replay's missing difficulties were generated in, as the replay format can't hold them.
    /// Replays without a record were played on the authored chart only.
    /// </summary>
    [Table("AutoDifficultyReplays")]
    public class AutoDifficultyReplayRecord
    {
        [PrimaryKey]
        public byte[] ReplayChecksum { get; set; }

        public AutoDifficultyStyle Style { get; set; }

        /// <summary>
        /// The model that made the notes. Another version would make different ones.
        /// </summary>
        public string ModelVersion { get; set; }
    }
}
