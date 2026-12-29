using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.BaseGames;
using YARG.Core.Input;
using YARG.Localization;
using YARG.Menu.Career;
using YARG.Menu.Navigation;
using YARG.Song;
using Game = YARG.BaseGames.BaseGame;

namespace YARG.Menu.BaseGame
{
    /// <summary>
    /// Picks the song set in the style of the Game Modes menu. Entries for a single set select it straight away;
    /// the rest open the list of their sets on the Set list page, or with Yellow select all of those sets at once.
    /// "Custom Content" swaps the entries for a second tier: the pack and charter lists, then Rock Band Network,
    /// YARG and Autocharter. Back returns to the first.
    /// </summary>
    public class BaseGameMenu : MonoBehaviour
    {
        // Matches the smaller main menu entries such as "Settings".
        private const float FONT_SIZE = 56f;
        // Matches the main menu's large entries such as "Quickplay".
        private const float LARGE_FONT_SIZE = 70f;
        private const float SEPARATOR_HEIGHT = 3f;

        private class Item
        {
            public string Label;
            /// <summary>Selected on confirm; null with no category means "Everything".</summary>
            public Game Game;
            /// <summary>The list this entry opens instead, if any.</summary>
            public SetCategory? Category;
            /// <summary>Whether a separator line goes above this entry.</summary>
            public bool SeparatorAbove;
            /// <summary>Whether the label uses the main menu's large size.</summary>
            public bool Large;
            /// <summary>The second-tier entries this entry shows instead, if any.</summary>
            public List<Item> SubItems;

            /// <summary>The sets behind this entry: its list's, its second tier's, or its own.</summary>
            public IEnumerable<Game> Sets => SubItems != null
                ? SubItems.SelectMany(sub => sub.Sets)
                : Category is { } category ? BaseGameLibrary.GetSets(category) : new[] { Game };
        }

        [SerializeField]
        private TextMeshProUGUI _versionText;
        [SerializeField]
        private TextMeshProUGUI _infoText;
        [SerializeField]
        private NavigationGroup _navigationGroup;
        [SerializeField]
        private NavigatableButton _entryTemplate;

        private readonly List<GameObject> _spawned = new();
        private BaseGameBackground _background;
        private List<Item> _mainItems;
        private List<Item> _items;
        /// <summary>Set while a set list is open on top, so coming back keeps the tier it was opened from.</summary>
        private bool _returningFromList;

        private void Awake()
        {
            _versionText.text = GlobalVariables.Instance.CurrentVersion;
            _background = BaseGameBackground.Create(transform);
            _navigationGroup.SelectionChanged += (_, _) => UpdatePreview();
        }

        private static List<Item> CreateMainItems()
        {
            var custom = new List<Item>
            {
                new() { Label = Localize.Key("Menu.Main.BaseGame.PacksBelowExpert"), Category = SetCategory.PacksBelowExpert },
                new() { Label = Localize.Key("Menu.Main.BaseGame.PacksExpert"), Category = SetCategory.PacksExpert },
                new() { Label = Localize.Key("Menu.Main.BaseGame.ChartersBelowExpert"), Category = SetCategory.ChartersBelowExpert, SeparatorAbove = true },
                new() { Label = Localize.Key("Menu.Main.BaseGame.ChartersExpert"), Category = SetCategory.ChartersExpert },
            };
            custom.AddRange(BaseGameLibrary.OtherCustomSets.Select((set, i) =>
                new Item { Label = set.DisplayName, Game = set, SeparatorAbove = i == 0 }));

            var items = new List<Item>
            {
                new() { Label = Localize.Key("Menu.Main.BaseGame.OfficialSets"), Game = BaseGameLibrary.OfficialSet, Large = true },
                new() { Label = Localize.Key("Menu.Main.BaseGame.EverythingBelowExpert"), Game = BaseGameLibrary.BelowExpertSet, Large = true },
                new() { Label = Localize.Key("Menu.Main.BaseGame.Everything"), Large = true },
                new() { Label = Localize.Key("Menu.Main.BaseGame.GuitarHero"), Category = SetCategory.GuitarHero, SeparatorAbove = true },
                new() { Label = Localize.Key("Menu.Main.BaseGame.RockBand"), Category = SetCategory.RockBand },
            };
            if (BaseGameLibrary.GetSets(SetCategory.Other).Count > 0)
                items.Add(new Item { Label = Localize.Key("Menu.Main.BaseGame.Other"), Category = SetCategory.Other });
            if (BaseGameLibrary.GetSets(SetCategory.RockHero).Count > 0)
                items.Add(new Item { Label = Localize.Key("Menu.Main.BaseGame.RockHero"), Category = SetCategory.RockHero });
            items.Add(new Item { Label = Localize.Key("Menu.Main.BaseGame.CustomContent"), SubItems = custom, SeparatorAbove = true });
            return items;
        }

        /// <summary>Replaces the entries on screen with <paramref name="items"/> and highlights the one at <paramref name="index"/>.</summary>
        private void ShowItems(List<Item> items, int index)
        {
            _navigationGroup.ClearNavigatables();
            foreach (var spawned in _spawned)
            {
                // Destroy happens at the end of the frame; hide it now so the layout drops it at once.
                spawned.SetActive(false);
                Destroy(spawned);
            }
            _spawned.Clear();
            _items = items;

            foreach (var item in _items)
            {
                if (item.SeparatorAbove)
                    CreateSeparator();

                var entry = Instantiate(_entryTemplate, _entryTemplate.transform.parent);
                entry.gameObject.SetActive(true);
                // Labels are set from code, so stop the template's LocalizeText from replacing them.
                foreach (var localize in entry.GetComponentsInChildren<LocalizeText>(true))
                    DestroyImmediate(localize);

                // The template is a Game Modes entry, which may carry a "New" badge.
                foreach (var child in entry.GetComponentsInChildren<Transform>(true))
                {
                    if (child.name == "Badge Container")
                        child.gameObject.SetActive(false);
                }

                // With the badge hidden, the only visible text left is the entry's label.
                var label = entry.GetComponentInChildren<TextMeshProUGUI>();
                label.fontSize = item.Large ? LARGE_FONT_SIZE : FONT_SIZE;
                label.text = item.Label;

                var chosen = item;
                entry.SetOnClickEvent(() => Choose(chosen));
                _navigationGroup.AddNavigatable(entry);
                _spawned.Add(entry.gameObject);
            }

            _navigationGroup.ClearSelection();
            _navigationGroup.SelectAt(Mathf.Clamp(index, 0, _items.Count - 1));
            UpdatePreview();
        }

        /// <summary>The entry of <paramref name="items"/> holding the selected set, or -1.</summary>
        private static int IndexOfSelected(List<Item> items)
        {
            var selected = BaseGameLibrary.Selected;
            int index = items.FindIndex(item => item.Category == null && item.SubItems == null && item.Game == selected);
            // A whole list chosen with Yellow highlights the entry for that list.
            if (index < 0 && selected != null)
                index = items.FindIndex(item => selected == (item.SubItems != null ? BaseGameLibrary.CustomContentSet
                    : item.Category is { } category ? BaseGameLibrary.GetGroup(category) : null));
            if (index < 0 && selected != null)
                index = items.FindIndex(item => item.Sets.Contains(selected));
            return index;
        }

        /// <summary>A thin line between groups of entries; it takes no selection.</summary>
        private void CreateSeparator()
        {
            var line = new GameObject("Separator", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            line.transform.SetParent(_entryTemplate.transform.parent, false);
            _spawned.Add(line);
            line.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.25f);
            var layout = line.GetComponent<LayoutElement>();
            layout.minHeight = SEPARATOR_HEIGHT;
            layout.preferredHeight = SEPARATOR_HEIGHT;
            layout.flexibleHeight = 0;
            // The entries' layout group may size children by their rects, so size the rect too.
            var width = ((RectTransform) _entryTemplate.transform).rect.width;
            ((RectTransform) line.transform).sizeDelta = new Vector2(width * 0.6f, SEPARATOR_HEIGHT);
        }

        private void OnEnable()
        {
            // Entries are built on first open, once the library has found the sets.
            _mainItems ??= CreateMainItems();

            // Back from a set list returns to the tier it was opened from; any other opening starts at the top tier.
            var items = _returningFromList && _items != null ? _items : _mainItems;
            _returningFromList = false;
            ShowItems(items, IndexOfSelected(items));

            _ = Navigator.Instance.PushScheme(new NavigationScheme(new()
            {
                new NavigationScheme.Entry(MenuAction.Up, "Menu.Common.Up", () => _navigationGroup.SelectPrevious()),
                new NavigationScheme.Entry(MenuAction.Down, "Menu.Common.Down", () => _navigationGroup.SelectNext()),
                new NavigationScheme.Entry(MenuAction.Green, "Menu.Common.Confirm",
                    () => _navigationGroup.ConfirmSelection()),
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", Back),
                new NavigationScheme.Entry(MenuAction.Yellow, "Menu.Main.BaseGame.SelectAll", SelectAll),
            }, true));
        }

        private void OnDisable()
        {
            Navigator.Instance?.PopScheme();
        }

        /// <summary>Previews the highlighted entry's artwork and song counts.</summary>
        private void UpdatePreview()
        {
            if (_navigationGroup.SelectedIndex is not { } selected || selected >= _items.Count)
                return;

            var item = _items[selected];
            var sets = item.Category != null || item.SubItems != null
                ? item.Sets.ToList()
                : null;
            _background.Show(BaseGameLibrary.GetBackground(sets?.FirstOrDefault() ?? item.Game));

            if (sets != null)
            {
                int songs = sets.Sum(set => BaseGameLibrary.GetStats(set).Songs);
                _infoText.text = sets.Count == 1
                    ? Localize.KeyFormat("Menu.Main.BaseGame.Info", item.Label, songs)
                    : Localize.KeyFormat("Menu.Main.BaseGame.InfoGroup", item.Label, sets.Count, songs);
            }
            else if (item.Game == null)
            {
                _infoText.text = Localize.KeyFormat("Menu.Main.BaseGame.InfoEverything", SongContainer.Count);
            }
            else
            {
                _infoText.text = Localize.KeyFormat("Menu.Main.BaseGame.Info", item.Label,
                    BaseGameLibrary.GetStats(item.Game).Songs);
            }
        }

        private void Choose(Item item)
        {
            if (item.SubItems != null)
            {
                ShowItems(item.SubItems, IndexOfSelected(item.SubItems));
                return;
            }

            if (item.Category is { } category)
            {
                _returningFromList = true;
                CareerListMenu.OpenSets(category, item.Label);
                return;
            }

            BaseGameLibrary.Select(item.Game);
            MenuManager.Instance.PopMenu();
        }

        /// <summary>Selects every set under the highlighted list entry (Guitar Hero, a pack list, Custom Content...).</summary>
        private void SelectAll()
        {
            if (_navigationGroup.SelectedIndex is not { } selected || selected >= _items.Count)
                return;

            var item = _items[selected];
            var group = item.SubItems != null ? BaseGameLibrary.CustomContentSet
                : item.Category is { } category ? BaseGameLibrary.GetGroup(category)
                : null;
            if (group == null)
                return;

            BaseGameLibrary.Select(group);
            MenuManager.Instance.PopMenu();
        }

        /// <summary>From the second tier, back to the first with its entry highlighted; otherwise leaves the page.</summary>
        private void Back()
        {
            int parent = _mainItems.FindIndex(item => item.SubItems == _items);
            if (parent >= 0)
            {
                ShowItems(_mainItems, parent);
                return;
            }

            MenuManager.Instance.PopMenu();
        }
    }
}
