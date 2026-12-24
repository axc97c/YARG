using System;
using System.Collections.Generic;
using YARG.Menu.ListMenu;

namespace YARG.Menu.Achievements
{
    /// <summary>The groups on the left of the achievements page.</summary>
    public class AchievementGroupList : ListMenu<AchievementGroupViewType, AchievementGroupView>
    {
        protected override int ExtraListViewPadding => 14;

        private List<AchievementGroupViewType> _groups = new();

        public event Action SelectionChanged;

        public void SetGroups(List<AchievementGroupViewType> groups)
        {
            _groups = groups;
            RequestViewListUpdate();
        }

        protected override List<AchievementGroupViewType> CreateViewList() => _groups;

        protected override void OnSelectedIndexChanged()
        {
            base.OnSelectedIndexChanged();
            SelectionChanged?.Invoke();
        }
    }
}
