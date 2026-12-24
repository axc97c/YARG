using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using YARG.Achievements;

namespace YARG.Menu.Achievements
{
    /// <summary>The unlocked steps of one achievement, shown as the highest of them.</summary>
    public class AchievementUnlockView : MonoBehaviour
    {
        [SerializeField]
        private AchievementIcon _icon;
        [SerializeField]
        private TextMeshProUGUI _nameText;
        [SerializeField]
        private TextMeshProUGUI _stepText;
        [SerializeField]
        private TextMeshProUGUI _text;

        public void Show(AchievementStatus status, IEnumerable<AchievementUnlock> unlocks)
        {
            int step = unlocks.Max(unlock => unlock.Step);
            _icon.Show(status);
            _nameText.text = status.Achievement.Name;
            _stepText.text = AchievementText.GetStep(status, step);
            _text.text = status.Achievement.Steps[step].Text;
        }
    }
}
