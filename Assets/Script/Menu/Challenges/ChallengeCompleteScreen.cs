using System;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core.Audio;
using YARG.Core.Input;
using YARG.Localization;
using YARG.Menu.BaseGame;
using YARG.Menu.Navigation;
using YARG.Settings;

namespace YARG.Menu.Challenges
{
    /// <summary>Congratulates on a challenge completed for the first time, over the challenge's page.</summary>
    public class ChallengeCompleteScreen : MonoBehaviour
    {
        private const float STAR_SIZE = 220f;
        private const float POP_SECONDS = 0.6f;

        private static readonly Color HEADING_COLOR = new(0.09f, 0.8f, 0.48f);

        private Action _onClosed;

        /// <param name="page">The challenge's page, which this covers until it is closed.</param>
        /// <param name="heading">Copied for the font of the large texts.</param>
        /// <param name="body">Copied for the font of the small texts.</param>
        public static ChallengeCompleteScreen Show(Transform page, TextMeshProUGUI heading, TextMeshProUGUI body,
            Sprite star, Sprite laurel, string title, string details, string background, Action onClosed)
        {
            var root = CreateChild("Challenge Complete", page);
            Stretch(root);
            root.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            // Hides the page, and keeps the mouse off it.
            root.gameObject.AddComponent<Image>().color = Color.black;

            // Leaves the art at about 35% of its apparent brightness, as blending is in linear space.
            var artwork = BaseGameBackground.Create(root, 0.9f);
            artwork.GetComponent<Canvas>().overrideSorting = false; // over the page, not below it
            artwork.Show(background);

            var emblem = CreateChild("Emblem", root);
            emblem.anchoredPosition = new Vector2(0f, 230f);
            AddImage(emblem, laurel, -STAR_SIZE * 0.75f, 1f);
            AddImage(emblem, star, 0f, 1f);
            AddImage(emblem, laurel, STAR_SIZE * 0.75f, -1f);

            var headline = AddText(root, heading, Localize.Key("Menu.Challenges.Complete"), 100f, 30f, 130f);
            headline.color = HEADING_COLOR;
            // Thickens the letters, so they stand out on any artwork.
            headline.outlineColor = HEADING_COLOR;
            headline.outlineWidth = 0.2f;
            AddText(root, heading, title, 52f, -65f, 70f);
            AddText(root, body, details, 36f, -215f, 170f);

            var screen = root.gameObject.AddComponent<ChallengeCompleteScreen>();
            screen._onClosed = onClosed;
            emblem.DOScale(1f, POP_SECONDS).From(0f).SetEase(Ease.OutBack).SetLink(root.gameObject);
            return screen;
        }

        private void Start()
        {
            Navigator.Instance.PushSchemeImmediate(new NavigationScheme(new()
            {
                new NavigationScheme.Entry(MenuAction.Green, "Menu.Common.Continue", Close),
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", Close, hide: true),
            }, false));

            GlobalAudioHandler.PlaySoundEffect(SfxSample.StarGold);
            if (SettingsManager.Settings.UseCrowdCheering.Value)
            {
                GlobalAudioHandler.PlaySoundEffect(SfxSample.CrowdStart);
            }
        }

        private void Close()
        {
            Navigator.Instance.PopScheme();
            GlobalAudioHandler.StopSoundEffect(SfxSample.CrowdStart, 1.0);
            Destroy(gameObject);
            _onClosed();
        }

        private static RectTransform CreateChild(string name, Transform parent)
        {
            var child = (RectTransform) new GameObject(name, typeof(RectTransform)).transform;
            child.SetParent(parent, false);
            return child;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private static void AddImage(Transform parent, Sprite sprite, float x, float scaleX)
        {
            var rect = CreateChild(sprite.name, parent);
            rect.anchoredPosition = new Vector2(x, 0f);
            rect.sizeDelta = new Vector2(STAR_SIZE, STAR_SIZE);
            rect.localScale = new Vector3(scaleX, 1f, 1f);
            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.preserveAspect = true;
        }

        private static TextMeshProUGUI AddText(Transform parent, TextMeshProUGUI template, string text, float size,
            float y, float height)
        {
            var label = Instantiate(template, parent);
            var rect = label.rectTransform;
            rect.anchorMin = new Vector2(0f, 0.5f);
            rect.anchorMax = new Vector2(1f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = new Vector2(0f, y);
            rect.sizeDelta = new Vector2(-200f, height);
            label.margin = Vector4.zero;
            label.alignment = TextAlignmentOptions.Center;
            label.enableAutoSizing = true; // only shrinks, for long names
            label.fontSizeMin = size / 2f;
            label.fontSizeMax = size;
            label.text = text;
            return label;
        }
    }
}
