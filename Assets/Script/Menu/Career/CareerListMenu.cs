using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using YARG.BaseGames;
using YARG.Career;
using YARG.Core.Input;
using YARG.Localization;
using YARG.Menu.ListMenu;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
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

        // TEMPORARY (Phase D): only used by the auto-open shortcut below.
        private bool _autoOpenChecked;

        private static SetCategory? _pendingCategory;
        private static string _pendingTitle;
        private SetCategory? _setCategory;
        private string _setTitle;
        private TextMeshProUGUI _headerText;
        private string _careerTitle;

        /// <summary>Opens this page listing the sets of <paramref name="category"/>, headed <paramref name="title"/>.</summary>
        public static void OpenSets(SetCategory category, string title)
        {
            _pendingCategory = category;
            _pendingTitle = title;
            MenuManager.Instance.PushMenu(MenuManager.Menu.CareerList);
        }

        protected override void Awake()
        {
            base.Awake();
            // The header's title is plain text in the prefab, so it is found by that text.
            _headerText = GetComponentsInChildren<TextMeshProUGUI>(true).FirstOrDefault(text => text.text == "Career");
            _careerTitle = _headerText?.text;
        }

        private bool IsOfficialList => _setCategory is SetCategory.GuitarHero or SetCategory.RockBand;

        protected override void OnEnable()
        {
            if (_pendingCategory != null)
            {
                _setCategory = _pendingCategory;
                _setTitle = _pendingTitle;
                _pendingCategory = null;
            }

            if (_headerText != null)
                _headerText.text = _setCategory != null ? _setTitle : _careerTitle;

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
        }

        protected override List<ViewType> CreateViewList()
        {
            var viewList = new List<ViewType>();

            if (_setCategory is { } category)
            {
                viewList.AddRange(BaseGameLibrary.GetSets(category).Select(set => new SetViewType(set, ChooseSet)));
                return viewList;
            }

            if (CustomContentManager.Careers == null)
            {
                return viewList;
            }

            foreach (var career in CustomContentManager.Careers.DefaultPresets)
            {
                if (!BaseGameLibrary.IsCareerInScope(career))
                    continue;

                viewList.Add(new CareerViewType(career));
            }

            foreach (var career in CustomContentManager.Careers.CustomPresets)
            {
                if (!BaseGameLibrary.IsCareerInScope(career))
                    continue;

                viewList.Add(new CareerViewType(career));
            }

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
                return;
            }

            _careerNameText.text = CurrentSelection?.GetPrimaryText(true);
            _careerDescriptionText.text = CurrentSelection?.GetSecondaryText(true);
        }

        /// <summary>The left panel's text for a set: song counts, career, charters and highlights.</summary>
        private string GetSetDetails(Set set)
        {
            var stats = BaseGameLibrary.GetStats(set);
            var lines = new List<string> { Localize.KeyFormat("Menu.Main.BaseGame.SongCount", stats.Songs) };

            if (set.DlcFolder != null)
            {
                lines.Add(Localize.KeyFormat("Menu.Main.BaseGame.InfoDlc", stats.Dlc) + " - " +
                    Localize.Key(BaseGameLibrary.IncludeDlc
                        ? "Menu.Main.BaseGame.DlcIncluded"
                        : "Menu.Main.BaseGame.DlcExcluded"));
            }

            if (stats.Songs > 0)
            {
                lines.Add(Localize.KeyFormat("Menu.Main.BaseGame.BelowExpertShare",
                    stats.BelowExpert * 100 / stats.Songs));
            }

            var career = CareerPreset.Defaults.FirstOrDefault(c => BaseGameLibrary.GetCareerSet(c) == set);
            if (career != null)
            {
                int main = career.Tiers.Count(tier => !tier.IsBonus);
                var line = Localize.KeyFormat("Menu.Main.BaseGame.CareerTiers", main, career.Tiers.Count - main);
                if (CareerMenu.HasActivePlayers())
                {
                    int done = CareerMenu.LoadProgress(career).Tiers.Count(tier => !tier.IsBonus && tier.Completed);
                    line += "  " + Localize.KeyFormat("Menu.Main.BaseGame.CareerProgress", done, main);
                }
                lines.Add(line);
            }

            // Packs credit their main charters; a charter's own set doesn't need to.
            if (_setCategory is SetCategory.PacksBelowExpert or SetCategory.PacksExpert)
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
