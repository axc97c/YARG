using TMPro;
using UnityEngine;
using YARG.Localization;

namespace YARG.Gameplay.HUD
{
    public class GenericPauseOption : MonoBehaviour
    {
        [SerializeField]
        private TextMeshProUGUI _optionText;

        [SerializeField]
        private string _localizationKey;

        private bool _hasCustomText;

        public string LocalizationKey => _localizationKey;

        /// <summary>Shows <paramref name="text"/> in place of the option's own text.</summary>
        public void SetText(string text)
        {
            // A menu can set this before the option itself wakes up.
            _hasCustomText = true;
            _optionText.text = text;
        }

        public void Awake()
        {
            if (_localizationKey == string.Empty || _hasCustomText)
            {
                return;
            }
            _optionText.text = Localize.Key(_localizationKey);
        }
    }
}