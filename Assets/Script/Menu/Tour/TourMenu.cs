using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.BaseGames;
using YARG.Core.Input;
using YARG.Localization;
using YARG.Menu.BaseGame;
using YARG.Menu.Data;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Menu.Updates;
using YARG.Tour;

namespace YARG.Menu.Tour
{
    /// <summary>
    /// All pages of the Tour mode. The pages of a run follow from <see cref="TourRun.Phase"/>, so a run goes on where it
    /// was, after a song as well as days later. This part has what the pages share.
    /// </summary>
    public partial class TourMenu : MonoBehaviour
    {
        private const float MARGIN = 48f;

        [SerializeField]
        private TextMeshProUGUI _headerText;
        [SerializeField]
        private RectTransform _content;
        [SerializeField]
        private NavigationGroup _items;
        [SerializeField]
        private TourUi _ui;

        /// <summary>The page on screen; null if the menu is closed.</summary>
        private RectTransform _page;
        private Action _back;
        private ScrollRect _scroll;
        private RectTransform _detailsPanel;
        private TextMeshProUGUI _detailsTitle;
        private TextMeshProUGUI _detailsText;
        /// <summary>What to show about each item of a list, in the same order.</summary>
        private readonly List<(string Title, string Text)> _details = new();

        /// <summary>The player whose progress is shown.</summary>
        private Guid? _playerId;

        private static Guid? CurrentPlayerId => TourSession.Player?.Profile.Id;

        private void Awake()
        {
            var background = BaseGameBackground.Create(transform, 0.85f);
            background.Show(BaseGameLibrary.GetBackground(null));
            _items.SelectionChanged += OnSelectionChanged;
        }

        private void OnEnable()
        {
            GameProgress.Stop();
            bool afterSong = GlobalVariables.State.CurrentTour != null;
            if (afterSong)
            {
                GlobalVariables.State = PersistentState.Default;
            }

            // Reading everything again would lose the result of a run that just ended. It is needed when a song never got
            // to its end, because that is where the song counts as failed.
            bool ended = TourSession.Rewards != null;
            if (!ended && (!afterSong || TourSession.Run.Phase == TourPhase.Playing))
            {
                TourSession.Open();
                ended = TourSession.Rewards != null;
            }

            _playerId = CurrentPlayerId;
            if (afterSong || ended)
            {
                ShowRun();
            }
            else
            {
                ShowTours();
            }
        }

        private void OnDisable() => ClosePage();

        private void OnDestroy() => _previewPlayer.Dispose();

        private void Update()
        {
            // Players can join, leave and switch profiles on any page
            if (_playerId != CurrentPlayerId && !DialogManager.Instance.IsDialogShowing)
            {
                _playerId = CurrentPlayerId;
                TourSession.Open();
                ShowTours();
            }
        }

        /// <summary>The back button in the header calls it too.</summary>
        public void GoBack() => _back();

        /// <summary>Shows what the player has to do next in the run.</summary>
        private void ShowRun()
        {
            switch (TourSession.Run.Phase)
            {
                case TourPhase.StartPerk or TourPhase.Perks:
                    ShowPerks();
                    break;
                case TourPhase.Stop:
                    ShowStop();
                    break;
                case TourPhase.Songs:
                    ShowSongs();
                    break;
                case TourPhase.Failed:
                    ShowFailed();
                    break;
                case TourPhase.Shop:
                    ShowShop();
                    break;
                case TourPhase.Ended:
                    ShowEnd();
                    break;
            }
        }

        #region Page parts

        /// <summary>Replaces the page on screen with an empty one.</summary>
        /// <param name="green">The name of the green button; null if there is nothing to choose.</param>
        /// <param name="other">Buttons that only this page has.</param>
        private void OpenPage(string header, string green, Action back, params NavigationScheme.Entry[] other)
        {
            ClosePage();
            _headerText.text = header;
            _back = back;
            _page = TourUi.Stretch(TourUi.Column(_content));

            var entries = new List<NavigationScheme.Entry>
            {
                new(MenuAction.Up, "Menu.Common.Up", context => _items.SelectPrevious(context.IsRepeat)),
                new(MenuAction.Down, "Menu.Common.Down", context => _items.SelectNext(context.IsRepeat)),
                // For cards, which are next to each other
                new(MenuAction.Left, "Menu.Common.Left", context => _items.SelectPrevious(context.IsRepeat), hide: true),
                new(MenuAction.Right, "Menu.Common.Right", context => _items.SelectNext(context.IsRepeat), hide: true),
                new(MenuAction.Red, "Menu.Common.Back", GoBack),
            };
            if (green != null)
            {
                entries.Insert(0, new NavigationScheme.Entry(MenuAction.Green, green, () => _items.ConfirmSelection()));
            }

            entries.AddRange(other);
            _ = Navigator.Instance.PushScheme(new NavigationScheme(entries, false));
        }

        private void ClosePage()
        {
            if (_page == null)
            {
                return;
            }

            StopPreview();
            _items.ClearNavigatables();
            _details.Clear();
            _scroll = null;
            _detailsTitle = _detailsText = null;
            // Destroying waits for the end of the frame
            _page.gameObject.SetActive(false);
            Destroy(_page.gameObject);
            _page = null;
            Navigator.Instance?.PopScheme();
        }

        /// <summary>A strip across the top of the page, for <see cref="AddStat"/>.</summary>
        private RectTransform AddStatBar()
        {
            var bar = TourUi.Child(_page, "Stat Bar").gameObject.AddComponent<Image>();
            bar.color = new Color(0.02f, 0.07f, 0.14f, 0.95f);
            TourUi.Group<HorizontalLayoutGroup>(bar.rectTransform, 64f, new RectOffset(56, 56, 0, 0), TextAnchor.MiddleLeft);
            return TourUi.Size(bar.rectTransform, height: 96f, flexWidth: 1);
        }

        private void AddStat(Transform bar, string label, string value, Color? color = null)
        {
            var stat = TourUi.Column(bar);
            _ui.Body(stat, label, 21f, TourUi.MUTED).textWrappingMode = TextWrappingModes.NoWrap;
            _ui.Heading(stat, value, 34f, color);
        }

        /// <summary>A number with a bar, which takes the space that the others leave.</summary>
        private void AddStat(Transform bar, string label, string value, float share, Color color)
        {
            var stat = TourUi.Size(TourUi.Column(bar, 4f), flexWidth: 1);
            _ui.Body(stat, label, 21f, TourUi.MUTED).textWrappingMode = TextWrappingModes.NoWrap;
            var row = TourUi.Row(stat, 20f);
            TourUi.Size(_ui.Bar(row, share, color, 18f), height: 18f, flexWidth: 1);
            _ui.Heading(row, value, 34f);
        }

        /// <summary>
        /// Fills the page with a list, and a panel beside it that tells more about the selected item.
        /// </summary>
        /// <returns>The parent for <see cref="AddRow"/>.</returns>
        private Transform AddList()
        {
            var body = TourUi.Size(TourUi.Row(_page), height: 0, flexWidth: 1, flexHeight: 1);
            var left = TourUi.Size(TourUi.Column(body, 0, new RectOffset(56, 56, 40, 40)), 0, 0, 1, 1);
            _detailsPanel = TourUi.Size(_ui.Panel(left, TourUi.PANEL), 0, 0, 1, 1).rectTransform;
            TourUi.Group<VerticalLayoutGroup>(_detailsPanel, 14f, new RectOffset(40, 40, 32, 32), TextAnchor.UpperLeft);
            _detailsTitle = TourUi.Size(_ui.Heading(_detailsPanel, "", 42f), 0, 52f, 1);
            _detailsText = TourUi.Size(_ui.Body(_detailsPanel, "", 28f), 0, 0, 1, 1);
            _detailsText.enableAutoSizing = true; // only shrinks
            _detailsText.fontSizeMin = 20f;
            _detailsText.fontSizeMax = 28f;

            _scroll = TourUi.Size(_ui.ScrollList(body), 0, 0, 1, 1);
            return _scroll.content;
        }

        /// <param name="details">Shown beside the list while the row is selected.</param>
        /// <returns>The right side of the row, for what belongs there.</returns>
        private RectTransform AddRow(Transform list, string title, string subtitle, string details, Action confirm,
            Color? color = null, string detailsTitle = null)
        {
            var row = _ui.ListRow(list, 80f);
            var texts = TourUi.Size(TourUi.Column(row.transform), 0, flexWidth: 1);
            var normal = color ?? MenuData.Colors.TrackDefaultPrimary;
            var heading = _ui.Heading(texts, title, 30f, normal);
            var line = _ui.Body(texts, subtitle, 22f, TourUi.MUTED);
            line.textWrappingMode = TextWrappingModes.NoWrap;
            line.gameObject.SetActive(!string.IsNullOrEmpty(subtitle));

            _details.Add((detailsTitle ?? title, details));
            TourUi.MakeSelectable(_items, row, confirm, selected =>
            {
                _ui.ShowSelected(row, selected);
                heading.color = selected ? Color.white : normal;
                line.color = selected ? MenuData.Colors.TrackSelectedSecondary : TourUi.MUTED;
            });
            return TourUi.Row(row.transform, 10f, align: TextAnchor.MiddleRight);
        }

        /// <summary>A title between rows.</summary>
        private void AddSection(Transform list, string title)
        {
            var section = _ui.ListRow(list, 56f);
            _ui.Heading(section.transform, title, 26f, MenuData.Colors.HeaderSecondary);
        }

        /// <summary>Cards next to each other, in what is left of the page.</summary>
        private Transform AddCardArea() => TourUi.Size(
            TourUi.Row(_page, 24f, new RectOffset((int) MARGIN, (int) MARGIN, 0, 0), TextAnchor.MiddleCenter),
            height: 0, flexWidth: 1, flexHeight: 1);

        /// <param name="count">How many cards have to fit.</param>
        /// <param name="onSelected">Called when the player moves to the card.</param>
        private RectTransform AddCard(Transform area, int count, float height, Action confirm, Action onSelected = null)
        {
            float width = Mathf.Min(430f, (1920f - 2 * MARGIN - 24f * (count - 1)) / count);
            var card = TourUi.Size(_ui.Panel(area, TourUi.PANEL), width, height);
            var outline = RuntimeNavigatable.CreateSelectionOutline(card.transform, MenuData.Colors.PrimaryText);
            outline.AddComponent<LayoutElement>().ignoreLayout = true;
            TourUi.MakeSelectable(_items, card, confirm, selected =>
            {
                outline.SetActive(selected);
                card.color = selected ? TourUi.SELECTED : TourUi.PANEL;
                if (selected)
                {
                    onSelected?.Invoke();
                }
            });
            TourUi.Group<VerticalLayoutGroup>(card.rectTransform, 8f, new RectOffset(24, 24, 24, 24), TextAnchor.UpperCenter);
            return card.rectTransform;
        }

        /// <summary>Selects an item once the page is complete.</summary>
        private void Select(int index) => _items.SelectAt(Mathf.Clamp(index, 0, _items.Count - 1));

        private void OnSelectionChanged(NavigatableBehaviour item, SelectionOrigin origin)
        {
            if (item == null || _detailsText == null)
            {
                return;
            }

            (_detailsTitle.text, _detailsText.text) = _details[_items.SelectedIndex.Value];
            if (origin != SelectionOrigin.Mouse)
            {
                ScrollTo((RectTransform) item.transform);
            }
        }

        private void ScrollTo(RectTransform row)
        {
            Canvas.ForceUpdateCanvases();
            float view = _scroll.viewport.rect.height;
            float hidden = Mathf.Max(0f, _scroll.content.rect.height - view);
            float top = -row.offsetMax.y;
            float bottom = -row.offsetMin.y;
            // A row at either end brings the section title or empty space beyond it into view
            float position = _items.SelectedIndex == 0 ? 0f : _items.SelectedIndex == _items.Count - 1 ? hidden
                : Mathf.Clamp(_scroll.content.anchoredPosition.y, bottom + row.rect.height - view, top - row.rect.height);
            _scroll.content.anchoredPosition = new Vector2(0f, Mathf.Clamp(position, 0f, hidden));
        }

        /// <summary>Asks before something that can't be undone.</summary>
        private static void Ask(string title, string message, string confirm, Action confirmed)
        {
            var dialog = DialogManager.Instance.ShowMessage(title, message);
            dialog.ClearButtons();
            dialog.AddDialogButton("Menu.Common.Cancel", MenuData.Colors.BrightButton, DialogManager.Instance.ClearDialog);
            dialog.AddDialogButton(confirm, MenuData.Colors.CancelButton, () =>
            {
                DialogManager.Instance.ClearDialog();
                confirmed();
            });
        }

        #endregion
    }
}
