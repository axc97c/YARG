using System;
using System.Collections.Generic;
using SQLite;

namespace YARG.Scores
{
    public class ChallengeDatabase
    {
        private readonly SQLiteConnection _db;

        public ChallengeDatabase(SQLiteConnection db)
        {
            _db = db;
        }

        public void Initialize()
        {
            _db.CreateTable<ChallengeRun>();
            _db.CreateTable<ChallengeAttempt>();
            _db.CreateTable<ChallengeCompletion>();
        }

        public List<ChallengeAttempt> GetAttempts(Guid playerId) =>
            _db.Query<ChallengeAttempt>("SELECT * FROM ChallengeAttempts WHERE PlayerId = ?", playerId);

        public List<ChallengeAttempt> GetAttempts(Guid playerId, string challengeId) =>
            _db.Query<ChallengeAttempt>(
                "SELECT * FROM ChallengeAttempts WHERE PlayerId = ? AND ChallengeId = ?", playerId, challengeId);

        public ChallengeAttempt GetAttempt(int id) => _db.Find<ChallengeAttempt>(id);

        /// <summary>Oldest first.</summary>
        public List<ChallengeRun> GetRuns(Guid playerId) =>
            _db.Query<ChallengeRun>("SELECT * FROM ChallengeRuns WHERE PlayerId = ? ORDER BY StartedAt, Id", playerId);

        /// <summary>Oldest first.</summary>
        public List<ChallengeRun> GetRuns(Guid playerId, string challengeId) =>
            _db.Query<ChallengeRun>(
                "SELECT * FROM ChallengeRuns WHERE PlayerId = ? AND ChallengeId = ? ORDER BY StartedAt, Id", playerId, challengeId);

        public List<ChallengeCompletion> GetCompletions(Guid playerId) =>
            _db.Query<ChallengeCompletion>("SELECT * FROM ChallengeCompletions WHERE PlayerId = ?", playerId);

        public List<ChallengeCompletion> GetAllCompletions() =>
            _db.Query<ChallengeCompletion>("SELECT * FROM ChallengeCompletions ORDER BY CompletedAt");

        /// <summary>Saves a new record and sets its id.</summary>
        public void Insert(object record) => _db.Insert(record);

        public void Update(ChallengeAttempt attempt) => _db.Update(attempt);
    }
}
