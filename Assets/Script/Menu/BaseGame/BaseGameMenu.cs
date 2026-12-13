using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using YARG.BaseGames;
using YARG.Core.Input;
using YARG.Localization;
using YARG.Menu.Navigation;
using YARG.Song;
using Game = YARG.BaseGames.BaseGame;

namespace YARG.Menu.BaseGame
{
    /// <summary>
    /// Picks the base game in the style of the Game Modes menu, in two layers: "Everything" and the
    /// game groups (plus any ungrouped games) first, then the games of the chosen group. Blue toggles
    /// whether DLC is included. Long lists show a window that scrolls with the selection.
    /// </summary>
    public class BaseGameMenu : MonoBehaviour
    {
        private const int VISIBLE_ENTRIES = 8;
        // Matches the smaller main menu entries such as "Settings".
        private const float FONT_SIZE = 56f;

        private class Item
        {
            public string Label;
            public Game Game;
            public List<Game> Group;
        }

        [SerializeField]
        private TextMeshProUGUI _versionText;
        [SerializeField]
        private TextMeshProUGUI _infoText;
        [SerializeField]
        private NavigationGroup _navigationGroup;
        [SerializeField]
        private NavigatableButton _entryTemplate;

        private readonly List<NavigatableButton> _entries = new();
        private readonly Dictionary<NavigatableButton, TextMeshProUGUI> _labels = new();
        private BaseGameBackground _background;

        private readonly List<Item> _items = new();
        private List<Game> _openGroup;
        private int _offset;

        private int VisibleCount => Mathf.Min(VISIBLE_ENTRIES, _items.Count);

        private void Awake()
        {
            _versionText.text = GlobalVariables.Instance.CurrentVersion;
            _background = BaseGameBackground.Create(transform);

            for (int i = 0; i < VISIBLE_ENTRIES; i++)
            {
                int index = i;
                _entries.Add(CreateEntry(() => Choose(_offset + index)));
            }

            _navigationGroup.SelectionChanged += (_, _) => UpdatePreview();
        }

        private NavigatableButton CreateEntry(UnityEngine.Events.UnityAction onClick)
        {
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
            label.fontSize = FONT_SIZE;
            _labels[entry] = label;

            entry.SetOnClickEvent(onClick);
            _navigationGroup.AddNavigatable(entry);
            return entry;
        }

        private void OnEnable()
        {
            // Open on the top layer, with the current game's group (or the game itself) selected.
            var selected = BaseGameLibrary.Selected;
            ShowLayer(null, item => item.Group != null ? item.Group.Contains(selected) : item.Game == selected);

            _ = Navigator.Instance.PushScheme(new NavigationScheme(new()
            {
                new NavigationScheme.Entry(MenuAction.Up, "Menu.Common.Up", () => Move(-1)),
                new NavigationScheme.Entry(MenuAction.Down, "Menu.Common.Down", () => Move(1)),
                new NavigationScheme.Entry(MenuAction.Green, "Menu.Common.Confirm",
                    () => _navigationGroup.ConfirmSelection()),
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", Back),
                new NavigationScheme.Entry(MenuAction.Blue, "Menu.Main.BaseGame.ToggleDlc", ToggleDlc),
            }, true));
        }

        private void OnDisable()
        {
            Navigator.Instance?.PopScheme();
        }

        /// <summary>
        /// Lists the top layer (<paramref name="group"/> null) or a group's games, selecting the first
        /// item that matches <paramref name="select"/>.
        /// </summary>
        private void ShowLayer(List<Game> group, System.Func<Item, bool> select)
        {
            _openGroup = group;
            _items.Clear();
            if (group == null)
            {
                _items.Add(new Item { Label = Localize.Key("Menu.Main.BaseGame.Everything") });
                var grouped = new HashSet<Game>();
                foreach (var (name, games) in BaseGameLibrary.Groups)
                {
                    _items.Add(new Item { Label = name, Group = games });
                    grouped.UnionWith(games);
                }

                foreach (var game in BaseGameLibrary.Games.Where(game => !grouped.Contains(game)))
                    _items.Add(new Item { Label = BaseGameLibrary.GetDisplayName(game), Game = game });
            }
            else
            {
                foreach (var game in group)
                    _items.Add(new Item { Label = BaseGameLibrary.GetDisplayName(game), Game = game });
            }

            for (int i = 0; i < _entries.Count; i++)
                _entries[i].gameObject.SetActive(i < VisibleCount);

            int index = Mathf.Max(0, _items.FindIndex(item => select(item)));
            _offset = Mathf.Clamp(index - VisibleCount / 2, 0, _items.Count - VisibleCount);
            RefreshLabels();
            _navigationGroup.ClearSelection();
            _navigationGroup.SelectAt(index - _offset);
            UpdatePreview();
        }

        /// <summary>Moves the selection, scrolling the window when it would leave it.</summary>
        private void Move(int delta)
        {
            int current = _offset + (_navigationGroup.SelectedIndex ?? 0);
            int next = ((current + delta) % _items.Count + _items.Count) % _items.Count;

            if (next < _offset)
                _offset = next;
            else if (next >= _offset + VisibleCount)
                _offset = next - VisibleCount + 1;

            RefreshLabels();
            _navigationGroup.SelectAt(next - _offset, SelectionOrigin.Navigation);
            UpdatePreview();
        }

        private void RefreshLabels()
        {
            for (int i = 0; i < VisibleCount; i++)
                _labels[_entries[i]].text = _items[_offset + i].Label;
        }

        /// <summary>Previews the highlighted item's artwork and song counts, and the DLC setting.</summary>
        private void UpdatePreview()
        {
            if (_navigationGroup.SelectedIndex is not { } selected || _offset + selected >= _items.Count)
                return;

            var item = _items[_offset + selected];
            var game = item.Group?.FirstOrDefault() ?? item.Game;
            _background.Show(BaseGameLibrary.GetBackground(game));
            _infoText.text = GetInfo(item) + "\n\n" + Localize.Key(BaseGameLibrary.IncludeDlc
                ? "Menu.Main.BaseGame.DlcIncluded"
                : "Menu.Main.BaseGame.DlcExcluded");
        }

        private static string GetInfo(Item item)
        {
            if (item.Group != null)
                return Localize.KeyFormat("Menu.Main.BaseGame.InfoGroup", item.Label, item.Group.Count);
            if (item.Game == null)
                return Localize.KeyFormat("Menu.Main.BaseGame.InfoEverything", SongContainer.Count);

            int songs = SongContainer.Songs.Count(song =>
                BaseGameCatalog.IsInScope(song.ActualLocation, item.Game, false));
            var info = Localize.KeyFormat("Menu.Main.BaseGame.Info", item.Label, songs);
            if (item.Game.DlcFolder != null)
            {
                int dlc = SongContainer.Songs.Count(song =>
                    BaseGameCatalog.IsInScope(song.ActualLocation, item.Game, true)) - songs;
                info += "\n" + Localize.KeyFormat("Menu.Main.BaseGame.InfoDlc", dlc);
            }

            var highlights = BaseGameLibrary.GetHighlights(item.Game);
            if (highlights.Count > 0)
            {
                info += "\n\n" + Localize.Key("Menu.Main.BaseGame.Highlights") + "\n" + string.Join("\n",
                    highlights.Select(song => BaseGameCatalog.TryGetCoverArtist(song.Artist, out var artist)
                        ? $"<size=70%>As Made Famous By</size> {artist} <color=#FFE04A>{song.Title}</color>"
                        : $"{artist} <color=#FFE04A>{song.Title}</color>"));
            }

            return info;
        }

        private void Choose(int index)
        {
            var item = _items[index];
            if (item.Group != null)
            {
                ShowLayer(item.Group, i => i.Game == BaseGameLibrary.Selected);
                return;
            }

            BaseGameLibrary.Select(item.Game);
            MenuManager.Instance.PopMenu();
        }

        private void ToggleDlc()
        {
            BaseGameLibrary.IncludeDlc = !BaseGameLibrary.IncludeDlc;
            UpdatePreview();
        }

        private void Back()
        {
            // Inside a group, back returns to the groups.
            if (_openGroup != null)
            {
                var group = _openGroup;
                ShowLayer(null, item => item.Group != null && item.Group.SequenceEqual(group));
                return;
            }

            MenuManager.Instance.PopMenu();
        }
    }
}
