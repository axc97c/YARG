using System.Collections.Generic;
using YARG.Menu.ListMenu;

namespace YARG.Menu.Achievements
{
    /// <summary>The achievements of the highlighted group, on the right of the achievements page.</summary>
    public class AchievementList : ListMenu<AchievementViewType, AchievementView>
    {
        protected override int ExtraListViewPadding => 7;

        private List<AchievementViewType> _achievements = new();

        public void SetAchievements(List<AchievementViewType> achievements)
        {
            _achievements = achievements;
            RequestViewListUpdate();
            SelectedIndex = 0;
        }

        protected override List<AchievementViewType> CreateViewList() => _achievements;
    }
}
