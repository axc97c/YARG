using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core;
using YARG.Core.Song;
using YARG.Menu.Data;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Navigation;

namespace YARG.Menu.Tour
{
    /// <summary>
    /// The building blocks of the Tour pages, which are built in code because they all consist of the same few things.
    /// </summary>
    [Serializable]
    public class TourUi
    {
        public static readonly Color PANEL    = new(0.035f, 0.035f, 0.07f, 0.96f);
        public static readonly Color SELECTED = new(0.02f, 0.13f, 0.22f, 0.98f);
        /// <summary>For what is still empty: a free place, a missing level, the rest of a bar.</summary>
        public static readonly Color EMPTY    = new(0.11f, 0.12f, 0.2f, 0.95f);
        public static readonly Color MUTED    = new(0.62f, 0.64f, 0.78f);
        public static readonly Color GOLD     = new(1f, 0.83f, 0.23f);
        /// <summary>Dark enough for white text.</summary>
        public static readonly Color DARK_GREEN  = new(0.02f, 0.3f, 0.18f);
        public static readonly Color DARK_BLUE   = new(0.03f, 0.2f, 0.42f);
        public static readonly Color DARK_ORANGE = new(0.5f, 0.17f, 0.02f);

        // From lowest to highest
        private static readonly Color[] _medals = { new(0.85f, 0.48f, 0.22f), new(0.8f, 0.87f, 0.95f), new(1f, 0.78f, 0.2f) };

        [SerializeField]
        private TMP_FontAsset _headingFont;
        [SerializeField]
        private TMP_FontAsset _bodyFont;
        [SerializeField]
        private Sprite _panel;
        [SerializeField]
        private Sprite _row;
        [SerializeField]
        private Sprite _selectedRow;
        [SerializeField]
        private Sprite _headingRow;
        [SerializeField]
        private Sprite _circle;
        [SerializeField]
        private Sprite _star;
        [SerializeField]
        private Sprite _emptyStar;
        [SerializeField]
        private Scrollbar _scrollbar;
        [SerializeField]
        private DifficultyRing _difficultyRing;

        #region Layout

        public static RectTransform Child(Transform parent, string name)
        {
            var child = (RectTransform) new GameObject(name, typeof(RectTransform)).transform;
            child.SetParent(parent, false);
            return child;
        }

        public static RectTransform Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            return rect;
        }

        public static RectTransform Column(Transform parent, float spacing = 0, RectOffset padding = null,
            TextAnchor align = TextAnchor.UpperLeft) =>
            Group<VerticalLayoutGroup>(Child(parent, "Column"), spacing, padding, align);

        public static RectTransform Row(Transform parent, float spacing = 0, RectOffset padding = null,
            TextAnchor align = TextAnchor.MiddleLeft) =>
            Group<HorizontalLayoutGroup>(Child(parent, "Row"), spacing, padding, align);

        /// <summary>Lines up the children of <paramref name="rect"/>, which decide their own size.</summary>
        public static RectTransform Group<T>(RectTransform rect, float spacing, RectOffset padding, TextAnchor align)
            where T : HorizontalOrVerticalLayoutGroup
        {
            var group = rect.gameObject.AddComponent<T>();
            group.spacing = spacing;
            group.padding = padding ?? new RectOffset();
            group.childAlignment = align;
            group.childControlWidth = group.childControlHeight = true;
            group.childForceExpandWidth = group.childForceExpandHeight = false;
            return rect;
        }

        /// <summary>Sets the size inside a group. Negative values leave the width or height to the contents.</summary>
        /// <param name="flexWidth">The share of the space that is left over.</param>
        public static T Size<T>(T item, float width = -1, float height = -1, float flexWidth = 0, float flexHeight = 0)
            where T : Component
        {
            if (!item.TryGetComponent<LayoutElement>(out var layout))
            {
                layout = item.gameObject.AddComponent<LayoutElement>();
            }

            layout.minWidth = layout.preferredWidth = width;
            layout.minHeight = layout.preferredHeight = height;
            layout.flexibleWidth = flexWidth;
            layout.flexibleHeight = flexHeight;
            return item;
        }

        #endregion

        #region Elements

        /// <summary>A line in the font of titles and numbers. It shrinks and then ends in "..." if it doesn't fit.</summary>
        public TextMeshProUGUI Heading(Transform parent, string text, float size, Color? color = null,
            TextAlignmentOptions align = TextAlignmentOptions.Left)
        {
            var label = Text(parent, _headingFont, text, size, color, align);
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.enableAutoSizing = true;
            label.fontSizeMin = size * 0.7f;
            label.fontSizeMax = size;
            return label;
        }

        public TextMeshProUGUI Body(Transform parent, string text, float size, Color? color = null,
            TextAlignmentOptions align = TextAlignmentOptions.TopLeft) =>
            Text(parent, _bodyFont, text, size, color, align);

        private static TextMeshProUGUI Text(Transform parent, TMP_FontAsset font, string text, float size, Color? color,
            TextAlignmentOptions align)
        {
            var label = Child(parent, "Text").gameObject.AddComponent<TextMeshProUGUI>();
            label.font = font;
            label.fontSize = size;
            label.color = color ?? Color.white;
            label.alignment = align;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.raycastTarget = false;
            label.text = text;
            return label;
        }

        public Image Panel(Transform parent, Color color)
        {
            var image = Child(parent, "Panel").gameObject.AddComponent<Image>();
            image.sprite = _panel;
            image.type = Image.Type.Sliced;
            image.color = color;
            return image;
        }

        public static Image Icon(Transform parent, Sprite sprite, float size, Color color)
        {
            var image = Child(parent, "Icon").gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.color = color;
            image.preserveAspect = true;
            image.raycastTarget = false;
            return Size(image, size, size);
        }

        /// <param name="index">The place in the medals of the rules.</param>
        public Image Medal(Transform parent, int index, float size) =>
            Icon(parent, _star, size, _medals[Mathf.Clamp(index, 0, _medals.Length - 1)]);

        public void Stars(Transform parent, int stars, float size)
        {
            for (int i = 0; i < 5; i++)
            {
                Icon(parent, i < stars ? _star : _emptyStar, size, i < stars ? GOLD : Color.white);
            }
        }

        /// <summary>One filled or empty dot for each of <paramref name="total"/>.</summary>
        public void Dots(Transform parent, int filled, int total, float size)
        {
            for (int i = 0; i < total; i++)
            {
                Icon(parent, _circle, size, i < filled ? MenuData.Colors.PrimaryText : EMPTY);
            }
        }

        /// <summary>The guitar with a song's rating around it, as in the music library.</summary>
        public void Rating(Transform parent, SongEntry song, float size)
        {
            var ring = UnityEngine.Object.Instantiate(_difficultyRing, parent);
            ring.SetInfo("guitar", Instrument.FiveFretGuitar, song[Instrument.FiveFretGuitar]);
            // Lets clicks through to what is behind it
            ring.gameObject.AddComponent<CanvasGroup>().blocksRaycasts = false;
            Size(ring, size, size);
        }

        public RectTransform Bar(Transform parent, float share, Color color, float height)
        {
            var back = Panel(parent, EMPTY);
            var fill = Panel(back.transform, color);
            // Rounded corners need a scale that keeps them inside a thin bar
            back.pixelsPerUnitMultiplier = fill.pixelsPerUnitMultiplier = 48f / height;
            Stretch(fill.rectTransform);
            SetBar(back.rectTransform, share);
            return Size(back.rectTransform, height: height);
        }

        public static void SetBar(RectTransform bar, float share)
        {
            var fill = bar.GetChild(0).GetComponent<Image>();
            fill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(share), 1f);
            fill.enabled = share > 0f;
        }

        public Scrollbar AddScrollbar(Transform parent) => UnityEngine.Object.Instantiate(_scrollbar, parent);

        /// <returns>The scroll view, whose content is a column.</returns>
        public ScrollRect ScrollList(Transform parent)
        {
            var view = Child(parent, "List");
            var viewport = Stretch(Child(view, "Viewport"));
            viewport.offsetMax = new Vector2(-15f, 0f);
            viewport.gameObject.AddComponent<RectMask2D>();
            // Without a picture the mouse wheel only works on the rows
            viewport.gameObject.AddComponent<Image>().color = Color.clear;

            var content = Column(viewport);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = Vector2.one;
            content.pivot = new Vector2(0.5f, 1f);
            content.offsetMin = content.offsetMax = Vector2.zero;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var scroll = view.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 60f;
            scroll.verticalScrollbar = AddScrollbar(view);
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            return scroll;
        }

        /// <summary>The background of a line in a list, which <see cref="ShowSelected"/> can highlight.</summary>
        public Image ListRow(Transform parent, float height)
        {
            var image = Child(parent, "List Row").gameObject.AddComponent<Image>();
            image.sprite = _row;
            Group<HorizontalLayoutGroup>(image.rectTransform, 20f, new RectOffset(32, 32, 0, 0), TextAnchor.MiddleLeft);
            return Size(image, height: height, flexWidth: 1);
        }

        /// <summary>The background of a heading in a list, which looks the same on every page.</summary>
        public Image HeadingRow(Transform parent, float height)
        {
            var band = ListRow(parent, height);
            band.sprite = _headingRow;
            return band;
        }

        /// <summary>A heading above some of the rows in a list, apart from the rows before it.</summary>
        public void Section(Transform list, string title)
        {
            if (list.childCount > 0)
            {
                Size(Child(list, "Gap"), height: 20f);
            }

            Heading(HeadingRow(list, 56f).transform, title, 28f, MenuData.Colors.HeaderPrimary).fontStyle = FontStyles.UpperCase;
        }

        public void ShowSelected(Image row, bool selected) => row.sprite = selected ? _selectedRow : _row;

        /// <summary>
        /// Lets the player reach something with strums, keys and the mouse, and choose it.
        /// </summary>
        public static void MakeSelectable(NavigationGroup group, Image background, Action confirm, Action<bool> showSelected)
        {
            // Before the navigatable, which selects itself when a button inside it is clicked
            var button = background.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.None };
            button.onClick.AddListener(() => confirm());

            var item = background.gameObject.AddComponent<RuntimeNavigatable>();
            item.ConfirmCallback = confirm;
            item.SelectionVisual = showSelected;
            item.SelectOnHover = true;
            group.AddNavigatable(item);
        }

        #endregion
    }
}
