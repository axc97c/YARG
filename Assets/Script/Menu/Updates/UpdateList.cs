using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using YARG.Menu.Data;
using YARG.Menu.Tour;

namespace YARG.Menu.Updates
{
    /// <summary>
    /// Text to scroll through with strums, the mouse or the scrollbar. Only has labels for the lines on screen, so it can
    /// be thousands of lines long.
    /// </summary>
    public class UpdateList : MonoBehaviour, IScrollHandler
    {
        private const float LINE_HEIGHT = 40f;
        private const int LINES_PER_NOTCH = 3;

        private readonly List<TextMeshProUGUI> _labels = new();
        /// <summary>Behind the labels, for the titles.</summary>
        private readonly List<Image> _bands = new();
        private IReadOnlyList<(string Text, bool IsTitle)> _lines;
        private TourUi _ui;
        private RectTransform _view;
        private Scrollbar _scrollbar;
        private int _top;

        /// <param name="parent">Decides the size.</param>
        public static UpdateList Create(TourUi ui, Transform parent, IReadOnlyList<(string Text, bool IsTitle)> lines)
        {
            var root = TourUi.Child(parent, "List");
            // Lets the mouse wheel work anywhere on it
            root.gameObject.AddComponent<Image>().color = Color.clear;
            var list = root.gameObject.AddComponent<UpdateList>();
            list._ui = ui;
            list._lines = lines;
            list._view = TourUi.Stretch(TourUi.Child(root, "Lines"));
            list._view.offsetMax = new Vector2(-30f, 0f);
            list._scrollbar = ui.AddScrollbar(root);
            list._scrollbar.onValueChanged.AddListener(list.OnScrollbar);
            return list;
        }

        /// <summary>Goes this many lines down, or up if it is negative.</summary>
        public void Scroll(int lines) => Show(_top + lines);

        public void ScrollPage(int pages) => Scroll(pages * Mathf.Max(1, _labels.Count - 1));

        public void OnScroll(PointerEventData data) => Scroll(data.scrollDelta.y > 0 ? -LINES_PER_NOTCH : LINES_PER_NOTCH);

        private void OnScrollbar(float value) => Show(Mathf.RoundToInt((1f - value) * Mathf.Max(0, _lines.Count - _labels.Count)));

        private void LateUpdate()
        {
            // The height is only known after the layout, and changes when the band strip appears
            int count = Mathf.FloorToInt(_view.rect.height / LINE_HEIGHT);
            if (count <= 0 || count == _labels.Count)
            {
                return;
            }

            while (_labels.Count < count)
            {
                var band = _ui.HeadingRow(_view, LINE_HEIGHT);
                var label = _ui.Body(band.transform, "", 26f, align: TextAlignmentOptions.Left);
                label.textWrappingMode = TextWrappingModes.NoWrap;
                var rect = band.rectTransform;
                (rect.anchorMin, rect.anchorMax, rect.pivot) = (new Vector2(0f, 1f), Vector2.one, new Vector2(0.5f, 1f));
                rect.sizeDelta = new Vector2(0f, LINE_HEIGHT);
                rect.anchoredPosition = new Vector2(0f, -LINE_HEIGHT * _labels.Count);
                _bands.Add(band);
                _labels.Add(label);
            }

            while (_labels.Count > count)
            {
                Destroy(_bands[^1].gameObject);
                _bands.RemoveAt(_bands.Count - 1);
                _labels.RemoveAt(_labels.Count - 1);
            }

            Show(_top);
        }

        private void Show(int top)
        {
            int hidden = Mathf.Max(0, _lines.Count - _labels.Count);
            _top = Mathf.Clamp(top, 0, hidden);
            for (int i = 0; i < _labels.Count; i++)
            {
                var (text, isTitle) = _top + i < _lines.Count ? _lines[_top + i] : ("", false);
                _labels[i].text = text;
                _labels[i].color = isTitle ? MenuData.Colors.HeaderPrimary : Color.white;
                _labels[i].fontStyle = isTitle ? FontStyles.UpperCase : FontStyles.Normal;
                _bands[i].enabled = isTitle;
            }

            _scrollbar.gameObject.SetActive(hidden > 0);
            _scrollbar.size = Mathf.Max(0.05f, (float) _labels.Count / Mathf.Max(1, _lines.Count));
            _scrollbar.SetValueWithoutNotify(hidden > 0 ? 1f - (float) _top / hidden : 1f);
        }
    }
}
