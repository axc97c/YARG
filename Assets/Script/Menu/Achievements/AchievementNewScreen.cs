using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using YARG.Achievements;
using YARG.Core.Audio;
using YARG.Core.Input;
using YARG.Localization;
using YARG.Menu.Navigation;

namespace YARG.Menu.Achievements
{
    /// <summary>
    /// Shows everything that was unlocked without anybody being told, over the achievements page: by plays from before
    /// achievements existed, or by a change to the file.
    /// </summary>
    public class AchievementNewScreen : MonoBehaviour
    {
        [SerializeField]
        private Transform _grid;
        /// <summary>Copied for each achievement; hidden itself.</summary>
        [SerializeField]
        private AchievementUnlockView _view;
        [SerializeField]
        private TextMeshProUGUI _pageText;
        [SerializeField]
        private int _pageSize = 21;

        private readonly List<AchievementUnlockView> _views = new();
        private List<IGrouping<AchievementStatus, AchievementUnlock>> _unlocks;
        private int _page;

        private int PageCount => (_unlocks.Count + _pageSize - 1) / _pageSize;

        public void Show(IEnumerable<(AchievementStatus Status, AchievementUnlock Unlock)> unlocks)
        {
            _unlocks = unlocks.GroupBy(item => item.Status, item => item.Unlock).ToList();
            gameObject.SetActive(true);
            ShowPage(0);
            GlobalAudioHandler.PlaySoundEffect(SfxSample.StarGold);
        }

        private void ShowPage(int page)
        {
            _page = page;
            _pageText.text = PageCount > 1 ? Localize.KeyFormat("Menu.Achievements.New.Page", page + 1, PageCount) : string.Empty;

            var items = _unlocks.Skip(page * _pageSize).Take(_pageSize).ToList();
            while (_views.Count < items.Count)
            {
                _views.Add(Instantiate(_view, _grid));
            }

            for (int i = 0; i < _views.Count; i++)
            {
                _views[i].gameObject.SetActive(i < items.Count);
                if (i < items.Count)
                {
                    _views[i].Show(items[i].Key, items[i]);
                }
            }

            AchievementContainer.MarkShown(items.SelectMany(item => item));
        }

        /// <summary>Goes to the next page, or closes the screen on the last one. A click does this too.</summary>
        public void Continue()
        {
            if (_page + 1 < PageCount)
            {
                ShowPage(_page + 1);
            }
            else
            {
                gameObject.SetActive(false);
            }
        }

        private void OnEnable()
        {
            Navigator.Instance.PushSchemeImmediate(new NavigationScheme(new()
            {
                new NavigationScheme.Entry(MenuAction.Green, "Menu.Common.Continue", Continue),
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", Continue, hide: true),
            }, false));
        }

        private void OnDisable()
        {
            Navigator.Instance?.PopScheme();
        }
    }
}
