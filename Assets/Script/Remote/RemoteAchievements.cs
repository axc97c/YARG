using System.Linq;
using YARG.Achievements;
using YARG.Scores;

namespace YARG.Remote
{
    /// <summary>What <c>GET /state</c> says about achievements.</summary>
    public static class RemoteAchievements
    {
        public static object GetState()
        {
            return new
            {
                total = AchievementContainer.Overview.Statuses.Count,
                plays = AchievementContainer.Plays.Count,
                unlocked = ScoreContainer.Achievements.GetUnlocks()
                    .Select(unlock => new { id = unlock.AchievementId, step = unlock.Step })
                    .ToArray(),
            };
        }
    }
}
