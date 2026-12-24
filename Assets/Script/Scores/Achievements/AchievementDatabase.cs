using System.Collections.Generic;
using SQLite;
using YARG.Achievements;

namespace YARG.Scores
{
    public class AchievementDatabase
    {
        // The records are plain classes without SQLite attributes, because the rules they belong to don't know it.
        private const CreateFlags KEY_FLAGS = CreateFlags.ImplicitPK | CreateFlags.AutoIncPK;

        private readonly SQLiteConnection _db;

        public AchievementDatabase(SQLiteConnection db)
        {
            _db = db;
        }

        public void Initialize()
        {
            _db.CreateTable<AchievementPlay>(KEY_FLAGS);
            _db.CreateTable<AchievementUnlock>(KEY_FLAGS);
            _db.CreateTable<AchievementEvent>(KEY_FLAGS);
        }

        public List<AchievementPlay> GetPlays() => _db.Query<AchievementPlay>("SELECT * FROM AchievementPlay");

        public List<AchievementUnlock> GetUnlocks() => _db.Query<AchievementUnlock>("SELECT * FROM AchievementUnlock");

        public List<AchievementEvent> GetEvents() =>
            _db.Query<AchievementEvent>("SELECT * FROM AchievementEvent ORDER BY Id");

        /// <summary>Saves new records together and sets their ids.</summary>
        public void Insert<T>(IEnumerable<T> records) => _db.InsertAll(records);

        public void Update(IEnumerable<AchievementUnlock> unlocks) => _db.UpdateAll(unlocks);

        public void MarkAllShown() => _db.Execute("UPDATE AchievementUnlock SET Shown = 1 WHERE Shown = 0");
    }
}
