using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using YARG.BaseGames;
using YARG.Career;
using YARG.Core.Input;
using YARG.Localization;
using YARG.Menu.BaseGame;
using YARG.Menu.ListMenu;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Menu.Updates;
using YARG.Player;
using YARG.Song;
using YARG.Settings.Customization;
using Set = YARG.BaseGames.BaseGame;

namespace YARG.Menu.Career
{
    /// <summary>
    /// Lists the careers, or, when opened through <see cref="OpenSets"/>, the song sets of one
    /// category for the main menu's Set page, with the highlighted set's details on the left.
    /// </summary>
    public class CareerListMenu : ListMenu<ViewType, CareerView>
    {
        [SerializeField]
        private TextMeshProUGUI _careerNameText;

        [SerializeField]
        private TextMeshProUGUI _careerDescriptionText;

        protected override int ExtraListViewPadding => 10;

        private static SetCategory? _pendingCategory;
        private static string _pendingTitle;
        private SetCategory? _setCategory;
        private string _setTitle;
        private TextMeshProUGUI _headerText;
        private BaseGameBackground _background;
        /// <summary>The progress sync that the numbers in the list are from.</summary>
        private DateTime? _syncedAt;

        /// <summary>Opens this page listing the sets of <paramref name="category"/>, headed <paramref name="title"/>.</summary>
        public static void OpenSets(SetCategory category, string title)
        {
            _pendingCategory = category;
            _pendingTitle = title;
            MenuManager.Instance.PushMenu(MenuManager.Menu.CareerList);
        }

        /// <summary>
        /// The careers offered for the selected set: its own generated careers, plus every custom career,
        /// since those aren't tied to a set.
        /// </summary>
        public static List<CareerPreset> GetCareers()
        {
            var careers = CustomContentManager.Careers;
            if (careers == null)
                return new List<CareerPreset>();

            return careers.DefaultPresets.Where(BaseGameLibrary.IsCareerInScope)
                .Concat(careers.CustomPresets)
                .ToList();
        }

        protected override void Awake()
        {
            base.Awake();
            // The header's title is plain text in the prefab, so it is found by that text.
            _headerText = GetComponentsInChildren<TextMeshProUGUI>(true).FirstOrDefault(text => text.text == "Career");
            _background = BaseGameBackground.Create(transform);
        }

        private bool IsOfficialList => _setCategory is SetCategory.GuitarHero or SetCategory.RockBand or SetCategory.Other;

        protected override void OnEnable()
        {
            // Only OpenSets shows sets; any other opening (including coming back from a career) lists
            // careers, so leaving the Set page some other way can't leave it stuck showing sets.
            _setCategory = _pendingCategory;
            _setTitle = _pendingTitle;
            _pendingCategory = null;

            if (_headerText != null)
            {
                _headerText.text = _setCategory != null
                    ? $"Set: {_setTitle}"
                    : $"Career: {BaseGameLibrary.Selected?.DisplayName ?? "Everything"}";
            }

            base.OnEnable();

            var entries = new List<NavigationScheme.Entry>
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
                    Back, hide: true),
            };
            // DLC only exists for the official games, so the toggle is only offered on their lists.
            if (IsOfficialList)
                entries.Add(new NavigationScheme.Entry(MenuAction.Blue, "Menu.Main.BaseGame.ToggleDlc", ToggleDlc));
            _ = Navigator.Instance.PushScheme(new NavigationScheme(entries, false));

            RequestViewListUpdate();
            if (_setCategory != null)
            {
                // Open on the selected set when it is in this list, else at the top.
                var selected = BaseGameLibrary.Selected;
                if (!SetIndexTo(view => view is SetViewType set && set.Set == selected))
                    SelectedIndex = 0;
            }

            UpdateDetails();

            PlayerContainer.PlayerAdded += OnPlayersChanged;
            PlayerContainer.PlayerRemoved += OnPlayersChanged;
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            Navigator.Instance.PopScheme();
            PlayerContainer.PlayerAdded -= OnPlayersChanged;
            PlayerContainer.PlayerRemoved -= OnPlayersChanged;
        }

        private void Update()
        {
            // The progress sync goes on while this page is open
            if (_syncedAt != GameProgress.SyncedAt)
            {
                Reload();
            }
        }

        private void OnPlayersChanged(YargPlayer _) => Reload();

        /// <summary>Reads the progress of the careers again.</summary>
        private void Reload()
        {
            RequestViewListUpdate();
            UpdateDetails();
        }

        protected override List<ViewType> CreateViewList()
        {
            _syncedAt = GameProgress.SyncedAt;
            var viewList = new List<ViewType>();

            if (_setCategory is { } category)
            {
                viewList.AddRange(BaseGameLibrary.GetSets(category).Select(set => new SetViewType(set, ChooseSet)));
                return viewList;
            }

            viewList.AddRange(GetCareers().Select(career => new CareerViewType(career)));
            return viewList;
        }

        protected override void OnSelectedIndexChanged()
        {
            base.OnSelectedIndexChanged();
            UpdateDetails();
        }

        private void UpdateDetails()
        {
            if (CurrentSelection is SetViewType view)
            {
                _careerNameText.text = view.Set.DisplayName;
                _careerDescriptionText.text = GetSetDetails(view.Set);
                _background.Show(BaseGameLibrary.GetBackground(view.Set));
                return;
            }

            _careerNameText.text = CurrentSelection?.GetPrimaryText(true);
            var career = (CurrentSelection as CareerViewType)?.Career;
            var careerSet = BaseGameLibrary.GetCareerSet(career);
            // A set's career shows the same details as the set page; a custom career has no set, so it
            // keeps its own description and shows the selected set's artwork.
            _careerDescriptionText.text = careerSet != null
                ? GetSetDetails(careerSet, career)
                : career?.Description;
            _background.Show(BaseGameLibrary.GetBackground(careerSet ?? BaseGameLibrary.Selected));
        }

        /// <summary>The left panel's text for a set: song counts, career, charters and highlights.</summary>
        /// <param name="career">The career to show, if the set has more than one; null for its first.</param>
        private string GetSetDetails(Set set, CareerPreset career = null)
        {
            // Judged from the set itself, not the list it's shown in, so the career list matches the set page.
            bool game = new[]
            {
                SetCategory.GuitarHero, SetCategory.RockBand, SetCategory.Other, SetCategory.RockHero,
            }.Any(category => BaseGameLibrary.GetSets(category).Contains(set));
            bool pack = new[]
            {
                SetCategory.PacksBelowExpert, SetCategory.PacksExpert,
            }.Any(category => BaseGameLibrary.GetSets(category).Contains(set));

            var stats = BaseGameLibrary.GetStats(set);
            var lines = new List<string> { Localize.KeyFormat("Menu.Main.BaseGame.SongCount", stats.Songs) };

            if (set.DlcFolder != null)
            {
                lines.Add(Localize.KeyFormat("Menu.Main.BaseGame.InfoDlc", stats.Dlc) + " - " +
                    Localize.Key(BaseGameLibrary.IncludeDlc
                        ? "Menu.Main.BaseGame.DlcIncluded"
                        : "Menu.Main.BaseGame.DlcExcluded"));
            }

            // The games and our own sets are what they are; the share is only useful for choosing packs and charters.
            if (stats.Songs > 0 && !game)
            {
                lines.Add(Localize.KeyFormat("Menu.Main.BaseGame.BelowExpertShare",
                    stats.BelowExpert * 100 / stats.Songs));
            }

            career ??= CareerPreset.Defaults.FirstOrDefault(c => BaseGameLibrary.GetCareerSet(c) == set);
            if (career != null)
            {
                var (done, main, _) = CareerMenu.CountTiers(career);
                var line = Localize.KeyFormat("Menu.Main.BaseGame.CareerTiers", main, career.Tiers.Count - main);
                if (done != null)
                {
                    line += "  " + Localize.KeyFormat("Menu.Main.BaseGame.CareerProgress", done, main);
                }
                lines.Add(line);
            }

            // Packs credit their main charters; a charter's own set doesn't need to.
            if (pack)
            {
                var charters = SongContainer.Songs
                    .Where(song => BaseGameCatalog.IsInScope(song.ActualLocation, set, false) &&
                        !string.IsNullOrWhiteSpace(song.Charter.Original))
                    .GroupBy(song => song.Charter.Original)
                    .OrderByDescending(group => group.Count())
                    .Take(3)
                    .Select(group => group.Key)
                    .ToList();
                if (charters.Count > 0)
                    lines.Add(Localize.KeyFormat("Menu.Main.BaseGame.ChartedBy", string.Join(", ", charters)));
            }

            var highlights = BaseGameLibrary.GetHighlights(set);
            if (highlights.Count > 0)
            {
                lines.Add("");
                lines.Add(Localize.Key("Menu.Main.BaseGame.Highlights"));
                lines.AddRange(highlights.Select(song =>
                    BaseGameCatalog.TryGetCoverArtist(song.Artist, out var artist)
                        ? $"<size=70%>As Made Famous By</size> {artist} <color=#FFE04A>{song.Title}</color>"
                        : $"{artist} <color=#FFE04A>{song.Title}</color>"));
            }

            return string.Join("\n", lines);
        }

        private void ToggleDlc()
        {
            BaseGameLibrary.IncludeDlc = !BaseGameLibrary.IncludeDlc;
            UpdateDetails();
        }

        private void ChooseSet(Set set)
        {
            BaseGameLibrary.Select(set);
            _setCategory = null;
            // Back past the Set page to the main menu.
            MenuManager.Instance.PopMenu();
            MenuManager.Instance.PopMenu();
        }

        private void Back()
        {
            _setCategory = null;
            MenuManager.Instance.PopMenu();
        }
    }
}
