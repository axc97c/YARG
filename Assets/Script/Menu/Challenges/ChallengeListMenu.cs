using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using YARG.BaseGames;
using YARG.Challenges;
using YARG.Core.Input;
using YARG.Localization;
using YARG.Menu.BaseGame;
using YARG.Menu.Career;
using YARG.Menu.ListMenu;
using YARG.Menu.Navigation;
using YARG.Player;

namespace YARG.Menu.Challenges
{
    /// <summary>
    /// Lists the challenges that have started: the live ones, then the past ones in folded weeks, with the
    /// highlighted challenge's details on the left.
    /// </summary>
    public class ChallengeListMenu : ListMenu<ViewType, CareerView>
    {
        [SerializeField]
        private TextMeshProUGUI _nameText;
        [SerializeField]
        private TextMeshProUGUI _detailsText;

        protected override int ExtraListViewPadding => 10;

        // Static because the menu is rebuilt after every song.
        /// <summary>The highlighted challenge's id or section's title.</summary>
        private static string _selectedKey;
        /// <summary>Titles of sections folded or unfolded by hand; past weeks start folded and the rest open.</summary>
        private static readonly HashSet<string> _toggledSections = new();

        private List<ChallengeSection> _sections = new();
        private Dictionary<string, ChallengeStatus> _statuses;
        private BaseGameBackground _background;

        protected override void Awake()
        {
            base.Awake();
            _background = BaseGameBackground.Create(transform, 0.85f);
        }

        protected override void OnEnable()
        {
            base.OnEnable();

            _ = Navigator.Instance.PushScheme(new NavigationScheme(new()
            {
                new NavigationScheme.Entry(MenuAction.Up, "Menu.Common.Up",
                    ctx => {
                        SetWrapAroundState(!ctx.IsRepeat);
                        SelectedIndex--;
                    }),
                new NavigationScheme.Entry(MenuAction.Down, "Menu.Common.Down",
                    ctx => {
                        SetWrapAroundState(!ctx.IsRepeat);
                        SelectedIndex++;
                    }),
                new NavigationScheme.Entry(MenuAction.Green, "Menu.Common.Confirm",
                    () => CurrentSelection?.ViewClick()),
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back",
                    () => MenuManager.Instance.PopMenu(), hide: true),
            }, false));

            PlayerContainer.PlayerAdded += OnPlayersChanged;
            PlayerContainer.PlayerRemoved += OnPlayersChanged;
            Reload();
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            PlayerContainer.PlayerAdded -= OnPlayersChanged;
            PlayerContainer.PlayerRemoved -= OnPlayersChanged;
            Navigator.Instance?.PopScheme();
        }

        private void OnPlayersChanged(YargPlayer _) => Reload();

        private void Reload()
        {
            var player = ChallengeContext.Player;
            _statuses = player == null ? null : ChallengeTracker.GetAllStatuses(player.Profile.Id);
            _sections = ChallengeText.GetSections(ChallengeContainer.Challenges, DateTime.Now);
            RequestViewListUpdate();

            string key = _selectedKey;
            if (!SetIndexTo(view => GetKey(view) == key) && !SetIndexTo(view => view is ChallengeViewType))
            {
                SelectedIndex = 0;
            }
        }

        private static string GetKey(ViewType view) => view switch
        {
            ChallengeViewType challenge      => challenge.Challenge.Id,
            ChallengeSectionViewType section => section.Section.Title,
            _                                => null,
        };

        private bool IsCollapsed(ChallengeSection section) => section.IsPast != _toggledSections.Contains(section.Title);

        private ChallengeStatus GetStatus(Challenge challenge) =>
            _statuses == null ? null : ChallengeMenu.HideAbandonedRun(challenge, _statuses[challenge.Id]);

        protected override List<ViewType> CreateViewList()
        {
            var viewList = new List<ViewType>();
            foreach (var section in _sections)
            {
                bool collapsed = IsCollapsed(section);
                viewList.Add(new ChallengeSectionViewType(section, ChallengeText.GetSectionStatus(section, _statuses),
                    collapsed, () => ToggleSection(section)));
                if (!collapsed)
                {
                    viewList.AddRange(section.Challenges.Select(challenge =>
                        new ChallengeViewType(challenge, GetStatus(challenge))));
                }
            }

            return viewList;
        }

        private void ToggleSection(ChallengeSection section)
        {
            if (!_toggledSections.Remove(section.Title))
            {
                _toggledSections.Add(section.Title);
            }

            // The header keeps its index (only rows after it change), so the selection stays on it.
            RequestViewListUpdate();
        }

        protected override void OnSelectedIndexChanged()
        {
            base.OnSelectedIndexChanged();
            _selectedKey = GetKey(CurrentSelection) ?? _selectedKey;

            switch (CurrentSelection)
            {
                case ChallengeViewType view:
                    _nameText.text = view.Challenge.Name;
                    _detailsText.text = ChallengeText.GetDetails(view.Challenge, view.Status, DateTime.Now);
                    _background.Show(GetBackground(view.Challenge));
                    break;
                case ChallengeSectionViewType view:
                    _nameText.text = view.Section.Title;
                    _detailsText.text = ChallengeText.GetSectionStatus(view.Section, _statuses) + "\n\n" +
                        string.Join("\n", view.Section.Challenges.Select(ChallengeText.GetTitle));
                    _background.Show(BaseGameLibrary.GetBackground(null));
                    break;
                default:
                    _nameText.text = Localize.Key("Menu.Challenges.EmptyName");
                    _detailsText.text = Localize.Key("Menu.Challenges.Empty");
                    _background.Show(BaseGameLibrary.GetBackground(null));
                    break;
            }
        }

        /// <summary>The artwork of the official game the challenge's first song is from.</summary>
        public static string GetBackground(Challenge challenge)
        {
            var song = challenge.Songs.FirstOrDefault()?.Entry;
            var game = song == null
                ? null
                : BaseGameLibrary.GetSets(SetCategory.GuitarHero)
                    .Concat(BaseGameLibrary.GetSets(SetCategory.RockBand))
                    .FirstOrDefault(set => BaseGameCatalog.IsInScope(song.ActualLocation, set, true));
            return BaseGameLibrary.GetBackground(game);
        }
    }
}
