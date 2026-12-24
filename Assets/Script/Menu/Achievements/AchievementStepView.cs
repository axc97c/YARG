using TMPro;
using UnityEngine;
using YARG.Achievements;
using YARG.Localization;

namespace YARG.Menu.Achievements
{
    /// <summary>One step on the details page: what to do, and how far it is or how it was unlocked.</summary>
    public class AchievementStepView : MonoBehaviour
    {
        [SerializeField]
        private GameObject _done;
        [SerializeField]
        private TextMeshProUGUI _text;
        [SerializeField]
        private AchievementBar _bar;
        /// <summary>Holds the bar, which is narrower than the text.</summary>
        [SerializeField]
        private GameObject _barRow;
        [SerializeField]
        private TextMeshProUGUI _info;

        /// <param name="index">Counted from 0.</param>
        public void Show(AchievementStatus status, int index)
        {
            var step = status.Achievement.Steps[index];
            var progress = status.Progress[index];
            bool done = index < status.StepsDone;

            _done.SetActive(done);
            _text.text = step.Text;
            _barRow.SetActive(!done);
            _bar.Show(AchievementText.GetProgress(step.Rule, progress), progress.Fraction);
            SetInfo(!done ? AchievementText.GetSubject(step.Rule, progress)
                : status.Unlocks[index] == null ? Localize.Key("Menu.Achievements.Unlocked")
                : AchievementText.GetUnlock(status.Unlocks[index]));
        }

        public void ShowSecret(AchievementStatus status)
        {
            _done.SetActive(false);
            _text.text = AchievementText.GetText(status);
            _barRow.SetActive(false);
            SetInfo(Localize.Key("Menu.Achievements.SecretDetails"));
        }

        private void SetInfo(string text)
        {
            _info.text = text;
            _info.gameObject.SetActive(text.Length > 0);
        }
    }
}
