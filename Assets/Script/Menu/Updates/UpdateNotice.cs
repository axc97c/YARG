using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Menu.Data;
using YARG.Menu.Tour;

namespace YARG.Menu.Updates
{
    /// <summary>
    /// Tells in the top right corner of the main menu that there is something new, or how far the download is.
    /// </summary>
    public class UpdateNotice : MonoBehaviour
    {
        private const float REFRESH_SECONDS = 0.25f;

        private RectTransform _panel;
        private TextMeshProUGUI _text;
        private float _nextRefresh;

        public static void Create(Transform menu, TMP_FontAsset font, Action open)
        {
            var root = TourUi.Stretch(TourUi.Child(menu, "Update Notice"));
            var notice = root.gameObject.AddComponent<UpdateNotice>();

            var panel = TourUi.Child(root, "Panel");
            panel.anchorMin = panel.anchorMax = panel.pivot = Vector2.one;
            panel.anchoredPosition = new Vector2(-50f, -50f);
            TourUi.Group<HorizontalLayoutGroup>(panel, 0f, new RectOffset(32, 32, 20, 20), TextAnchor.MiddleLeft);
            var fitter = panel.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            panel.gameObject.AddComponent<Image>().color = TourUi.SELECTED;
            var button = panel.gameObject.AddComponent<Button>();
            button.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.None };
            button.onClick.AddListener(() => open());

            var text = TourUi.Child(panel, "Text").gameObject.AddComponent<TextMeshProUGUI>();
            text.font = font;
            text.fontSize = 30f;
            text.color = MenuData.Colors.PrimaryText;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.raycastTarget = false;

            (notice._panel, notice._text) = (panel, text);
            panel.gameObject.SetActive(false);
        }

        private void OnEnable() => _nextRefresh = 0f;

        private void Update()
        {
            if (Time.unscaledTime < _nextRefresh)
            {
                return;
            }

            _nextRefresh = Time.unscaledTime + REFRESH_SECONDS;
            string text = UpdateText.GetNotice(GameUpdater.Updater);
            _panel.gameObject.SetActive(text != null);
            if (text != null)
            {
                _text.text = text;
            }
        }
    }
}
