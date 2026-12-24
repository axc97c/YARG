using System;
using System.Collections.Generic;
using SQLite;

namespace YARG.Scores
{
    public class TourDatabase
    {
        private readonly SQLiteConnection _db;

        public TourDatabase(SQLiteConnection db)
        {
            _db = db;
        }

        public void Initialize()
        {
            _db.CreateTable<TourRunRecord>();
            _db.CreateTable<TourProfileRecord>();
        }

        /// <summary>Newest first.</summary>
        public List<TourRunRecord> GetRuns(Guid playerId) =>
            _db.Query<TourRunRecord>("SELECT * FROM TourRuns WHERE PlayerId = ? ORDER BY StartedAt DESC, Id DESC", playerId);

        /// <summary>Those of all players, newest first.</summary>
        public List<TourRunRecord> GetAllRuns() => _db.Query<TourRunRecord>("SELECT * FROM TourRuns ORDER BY StartedAt DESC, Id DESC");

        /// <summary>Null for a player who has never played a tour.</summary>
        public TourProfileRecord GetProfile(Guid playerId) => _db.Find<TourProfileRecord>(playerId);

        /// <summary>Saves a run, and sets its id if it is new.</summary>
        public void Save(TourRunRecord run)
        {
            if (run.Id == 0)
            {
                _db.Insert(run);
            }
            else
            {
                _db.Update(run);
            }
        }

        public void Save(TourProfileRecord profile) => _db.InsertOrReplace(profile);

        /// <summary>Saves the end of a run together with what it changed, so that a crash can't leave just one of them.</summary>
        public void Save(TourRunRecord run, TourProfileRecord profile) => _db.RunInTransaction(() =>
        {
            Save(run);
            Save(profile);
        });
    }
}
