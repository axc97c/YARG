using YARG.Menu.ListMenu;

namespace YARG.Menu.Achievements
{
    public class AchievementGroupView : ViewObject<AchievementGroupViewType>
    {
        public override void Show(bool selected, AchievementGroupViewType viewType)
        {
            base.Show(selected, viewType);
            if (selected && !viewType.IsFocused)
            {
                SetBackground(false, BaseViewType.BackgroundType.Category);
            }
        }

        public void Click() => ViewType.OnClick();
    }
}
