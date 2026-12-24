using UnityEngine;
using YARG.Menu.ListMenu;

namespace YARG.Menu.Achievements
{
    public class AchievementView : ViewObject<AchievementViewType>
    {
        [Space]
        [SerializeField]
        private AchievementIcon _achievementIcon;
        [SerializeField]
        private AchievementPips _pips;
        [SerializeField]
        private AchievementBar _bar;

        public override void Show(bool selected, AchievementViewType viewType)
        {
            base.Show(selected && viewType.IsFocused, viewType);
            _achievementIcon.Show(viewType.Status);
            _pips.Show(viewType.Status);
            _bar.gameObject.SetActive(!viewType.Status.IsHidden);
            _bar.Show(viewType.Status);
        }

        public void Click() => ViewType.OnClick();
    }
}
