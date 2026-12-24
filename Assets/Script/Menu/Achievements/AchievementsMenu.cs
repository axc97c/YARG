using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using YARG.Achievements;
using YARG.BaseGames;
using YARG.Core.Input;
using YARG.Localization;
using YARG.Menu.BaseGame;
using YARG.Menu.ListMenu;
using YARG.Menu.Navigation;

namespace YARG.Menu.Achievements
{
    /// <summary>
    /// All achievements: the groups on the left, and those of the highlighted group on the right. One of the two lists
    /// has the focus: confirming a group goes to its achievements, and confirming one of those opens its details.
    /// </summary>
    public class AchievementsMenu : MonoBehaviour, IListMenuLayoutRefresh
    {
        private const int NEARLY_THERE_COUNT = 5;

        [SerializeField]
        private TextMeshProUGUI _headerText;
        [SerializeField]
        private TextMeshProUGUI _totalText;
        [SerializeField]
        private AchievementGroupList _groupList;
        [SerializeField]
        private AchievementList _list;
        [SerializeField]
        private AchievementDetails _details;
        [SerializeField]
        private AchievementNewScreen _newScreen;

        [Space]
        [SerializeField]
        private GameObject _errors;
        [SerializeField]
        private TextMeshProUGUI _errorsText;
        [SerializeField]
        private GameObject _empty;
        [SerializeField]
        private TextMeshProUGUI _emptyText;

        private bool _inList;
        private bool _justOpened;

        public BaseViewType SelectedRow => _inList ? _list.CurrentSelection : _groupList.CurrentSelection;

        private void Awake()
        {
            BaseGameBackground.Create(transform, 0.85f).Show(BaseGameLibrary.GetBackground(null));
            _headerText.text = Localize.Key("Menu.Achievements.Name");
            _groupList.SelectionChanged += ShowGroup;
        }

        private void OnEnable()
        {
            _ = Navigator.Instance.PushScheme(new NavigationScheme(new()
            {
                new NavigationScheme.Entry(MenuAction.Up, "Menu.Common.Up", context => Move(-1, context)),
                new NavigationScheme.Entry(MenuAction.Down, "Menu.Common.Down", context => Move(1, context)),
                new NavigationScheme.Entry(MenuAction.Green, "Menu.Common.Confirm", Confirm),
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", GoBack, hide: true),
            }, false));

            _justOpened = true;

            // Shows changes to the file right away
            AchievementContainer.Update();
            ShowErrors();
            ShowGroups();

            var unshown = AchievementContainer.GetUnshown();
            if (unshown.Count > 0)
            {
                _newScreen.Show(unshown);
            }
        }

        private void LateUpdate()
        {
            // The lists were filled before their layout was active, which leaves them in the wrong place
            if (_justOpened)
            {
                _justOpened = false;
                OnViewportChanged();
            }
        }

        private void OnDisable()
        {
            _details.gameObject.SetActive(false);
            _newScreen.gameObject.SetActive(false);
            Navigator.Instance?.PopScheme();
        }

        private void ShowErrors()
        {
            bool empty = AchievementContainer.Overview.Statuses.Count == 0;
            string errors = AchievementText.GetErrors(AchievementContainer.Errors);
            _list.gameObject.SetActive(!empty);
            _empty.SetActive(empty);
            _emptyText.text = errors;
            _errors.SetActive(!empty && errors.Length > 0);
            _errorsText.text = errors;
        }

        private void ShowGroups()
        {
            var overview = AchievementContainer.Overview;
            _totalText.text = overview.Statuses.Count == 0
                ? string.Empty
                : Localize.KeyFormat("Menu.Achievements.Total", AchievementText.GetCount(overview.Statuses));

            var groups = overview.Statuses.GroupBy(status => status.Achievement.Group)
                .Select(group => (group.Key.Name, Statuses: group.ToList()))
                .Select(group => CreateGroup(group.Name, AchievementText.GetCount(group.Statuses), group.Statuses))
                .ToList();
            var nearlyThere = overview.GetNearlyThere(NEARLY_THERE_COUNT).ToList();
            if (nearlyThere.Count > 0)
            {
                groups.Insert(0, CreateGroup(Localize.Key("Menu.Achievements.NearlyThere"), string.Empty, nearlyThere));
            }

            _inList = false;
            _groupList.SetGroups(groups);
            _groupList.SelectedIndex = 0;

            AchievementGroupViewType CreateGroup(string name, string count, List<AchievementStatus> statuses) =>
                new(name, count, statuses, () => !_inList, ClickGroup);
        }

        private void ShowGroup()
        {
            var statuses = _groupList.CurrentSelection?.Statuses ?? new List<AchievementStatus>();
            _list.SetAchievements(statuses.Select(status => new AchievementViewType(status, () => _inList, ClickAchievement))
                .ToList());
        }

        private void Move(int direction, NavigationContext context)
        {
            if (_inList)
            {
                _list.SetWrapAroundState(!context.IsRepeat);
                _list.SelectedIndex += direction;
            }
            else
            {
                _groupList.SetWrapAroundState(!context.IsRepeat);
                _groupList.SelectedIndex += direction;
            }
        }

        private void Confirm()
        {
            if (!_inList)
            {
                SetFocus(_list.CurrentSelection != null);
            }
            else
            {
                _details.Show(_list.CurrentSelection.Status);
            }
        }

        private void GoBack()
        {
            if (_inList)
            {
                SetFocus(false);
            }
            else
            {
                MenuManager.Instance.PopMenu();
            }
        }

        /// <summary>The back button in the header. With the mouse both lists are at hand, so it skips the groups.</summary>
        public void Close()
        {
            if (_details.gameObject.activeSelf)
            {
                _details.gameObject.SetActive(false);
            }
            else
            {
                MenuManager.Instance.PopMenu();
            }
        }

        private void SetFocus(bool inList)
        {
            _inList = inList;
            _groupList.RefreshViewsObjects();
            _list.RefreshViewsObjects();
        }

        private void ClickGroup(AchievementGroupViewType group)
        {
            SetFocus(false);
            _groupList.SelectedIndex = _groupList.ViewList.ToList().IndexOf(group);
        }

        private void ClickAchievement(AchievementViewType achievement)
        {
            SetFocus(true);
            _list.SelectedIndex = _list.ViewList.ToList().IndexOf(achievement);
            _details.Show(achievement.Status);
        }

        public void OnViewportChanged()
        {
            _groupList.OnViewportChanged();
            _list.OnViewportChanged();
        }
    }
}
