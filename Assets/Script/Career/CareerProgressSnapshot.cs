using System.Collections.Generic;
using YARG.Scores;

namespace YARG.Career
{
    // Raw progress rows for a single career save, loaded in one go so progress can be
    // evaluated above the database layer (see CareerEvaluation).
    public class CareerProgressSnapshot
    {
        public int CareerSaveId;
        /// <summary>The version of the career when it was started; 0 if it wasn't yet.</summary>
        public int CareerVersion;

        public List<CareerSongCompletions> Completions = new();
        public List<CareerTierProgress> TierProgress = new();
        /// <summary>The scores of the completions, by their GameRecordId: one for each player.</summary>
        public List<PlayerScoreRecord> Scores = new();
    }
}
