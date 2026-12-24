using System.Linq;
using TMPro;
using UnityEngine;
using YARG.Achievements;

namespace YARG.Menu.Achievements
{
    /// <summary>An achievement that came closer to its next step.</summary>
    public class AchievementMovedView : MonoBehaviour
    {
        [SerializeField]
        private AchievementIcon _icon;
        [SerializeField]
        private TextMeshProUGUI _nameText;
        [SerializeField]
        private TextMeshProUGUI _changeText;
        [SerializeField]
        private AchievementBar _bar;

        /// <param name="before">Where everything stood before the song.</param>
        public void Show(AchievementStatus status, AchievementOverview before)
        {
            var rule = status.Achievement.Steps[status.StepsDone].Rule;
            var last = before.Statuses.First(item => item.Achievement.Id == status.Achievement.Id).Next;
            _icon.Show(status);
            _nameText.text = status.Achievement.Name;
            _changeText.text = AchievementText.GetChange(rule, last, status.Next);
            _bar.Show(AchievementText.GetProgress(rule, status.Next), status.Next.Fraction, last.Fraction);
        }
    }
}
