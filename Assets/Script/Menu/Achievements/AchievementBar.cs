using TMPro;
using UnityEngine;
using YARG.Achievements;

namespace YARG.Menu.Achievements
{
    /// <summary>A progress bar with the numbers in it.</summary>
    public class AchievementBar : MonoBehaviour
    {
        /// <summary>What was there before; the rest of the progress is brighter.</summary>
        [SerializeField]
        private RectTransform _before;
        [SerializeField]
        private RectTransform _now;
        [SerializeField]
        private TextMeshProUGUI _text;

        public void Show(string text, double fraction) => Show(text, fraction, fraction);

        public void Show(string text, double fraction, double before)
        {
            _text.text = text;
            _now.anchorMax = new Vector2((float) fraction, 1f);
            _before.anchorMax = new Vector2((float) before, 1f);
        }

        /// <summary>Progress in the next step, or full when there is none left.</summary>
        public void Show(AchievementStatus status) =>
            Show(AchievementText.GetState(status), status.Next?.Fraction ?? 1);
    }
}
