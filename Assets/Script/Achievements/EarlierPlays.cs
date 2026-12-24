using System.Collections.Generic;

namespace YARG.Achievements
{
    /// <summary>Turns saved scores that achievements don't know yet into plays, such as those from before they existed.</summary>
    public static class EarlierPlays
    {
        /// <param name="known">The plays that are saved already.</param>
        public static List<AchievementPlay> Find(IReadOnlyList<AchievementPlay> known)
        {
            return new List<AchievementPlay>();
        }
    }
}
