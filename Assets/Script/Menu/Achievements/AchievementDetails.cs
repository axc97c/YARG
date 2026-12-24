using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Achievements;
using YARG.Core.Input;
using YARG.Localization;
using YARG.Menu.Navigation;

namespace YARG.Menu.Achievements
{
    /// <summary>
    /// Everything about one achievement, over the lists of the achievements page: its steps, and for something to
    /// collect what is still missing.
    /// </summary>
    public class AchievementDetails : MonoBehaviour
    {
        private const float SCROLL_DISTANCE = 114f; // three rows of names
        private const float SCROLL_DISTANCE_HELD = 38f;

        [SerializeField]
        private AchievementIcon _icon;
        [SerializeField]
        private TextMeshProUGUI _nameText;
        [SerializeField]
        private TextMeshProUGUI _infoText;

        [Space]
        [SerializeField]
        private ScrollRect _scrollRect;
        // Copied for each step, heading and list; hidden themselves
        [SerializeField]
        private AchievementStepView _step;
        [SerializeField]
        private TextMeshProUGUI _heading;
        [SerializeField]
        private GridLayoutGroup _names;
        /// <summary>Inside <see cref="_names"/>.</summary>
        [SerializeField]
        private TextMeshProUGUI _itemName;

        private readonly List<GameObject> _content = new();

        public void Show(AchievementStatus status)
        {
            // Before filling it, as layouts don't work on inactive objects
            gameObject.SetActive(true);

            _icon.Show(status);
            _nameText.text = AchievementText.GetName(status);
            var achievement = status.Achievement;
            _infoText.text = status.IsHidden
                ? achievement.Group.Name
                : achievement.Group.Name + "\n" + Localize.Key("Menu.Achievements.Level", achievement.Level);

            foreach (var item in _content)
            {
                // Destroying waits until the end of the frame, too late for the layout
                item.SetActive(false);
                Destroy(item);
            }

            _content.Clear();
            if (status.IsHidden)
            {
                AddCopy(_step).ShowSecret(status);
            }
            else
            {
                for (int i = 0; i < achievement.Steps.Count; i++)
                {
                    AddCopy(_step).Show(status, i);
                }

                AddLists(status);
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate(_scrollRect.content);
            _scrollRect.verticalNormalizedPosition = 1f;
            _scrollRect.velocity = Vector2.zero;
        }

        /// <summary>What is missing for the next step, and below it what isn't.</summary>
        private void AddLists(AchievementStatus status)
        {
            if (status.IsFinished)
            {
                return;
            }

            string heading = AchievementText.GetMissingHeading(status.Achievement.Steps[status.StepsDone].Rule, status.Next);
            if (heading.Length == 0)
            {
                return;
            }

            AddList(heading, status.Next.Missing);
            if (status.Next.Done.Count > 0)
            {
                AddList(Localize.KeyFormat("Menu.Achievements.Done", status.Next.Done.Count), status.Next.Done);
            }
        }

        private void AddList(string heading, IEnumerable<string> names)
        {
            AddCopy(_heading).text = heading;
            var list = AddCopy(_names);
            foreach (string item in names)
            {
                var label = Instantiate(_itemName, list.transform);
                label.text = item;
                label.gameObject.SetActive(true);
            }
        }

        private T AddCopy<T>(T template) where T : Component
        {
            var copy = Instantiate(template, _scrollRect.content);
            copy.gameObject.SetActive(true);
            _content.Add(copy.gameObject);
            return copy;
        }

        private void OnEnable()
        {
            Navigator.Instance.PushSchemeImmediate(new NavigationScheme(new()
            {
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", () => gameObject.SetActive(false)),
                new NavigationScheme.Entry(MenuAction.Up, "Menu.Common.Scroll", context => Scroll(-1, context)),
                new NavigationScheme.Entry(MenuAction.Down, "Menu.Common.Scroll", context => Scroll(1, context)),
            }, false));
        }

        private void OnDisable()
        {
            Navigator.Instance?.PopScheme();
        }

        private void Scroll(int direction, NavigationContext context)
        {
            var content = _scrollRect.content;
            float longest = Math.Max(content.rect.height - _scrollRect.viewport.rect.height, 0f);
            float distance = context.IsRepeat ? SCROLL_DISTANCE_HELD : SCROLL_DISTANCE;
            content.anchoredPosition = new Vector2(content.anchoredPosition.x,
                Mathf.Clamp(content.anchoredPosition.y + direction * distance, 0f, longest));
        }
    }
}
