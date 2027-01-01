using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Cysharp.Text;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;
using YARG.Audio;
using YARG.BaseGames;
using YARG.Career;
using YARG.Core;
using YARG.Core.IO;
using YARG.Core.Song;
using YARG.Core.Input;
using YARG.Core.Logging;
using YARG.Helpers;
using YARG.Helpers.Extensions;
using YARG.Localization;
using YARG.Menu.BaseGame;
using YARG.Menu.Data;
using YARG.Menu.ListMenu;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Navigation;
using YARG.Menu.Overshell;
using YARG.Menu.Persistent;
using YARG.Player;
using YARG.Playlists;
using YARG.Scores;
using YARG.Settings;
using LibrarySongView = YARG.Menu.MusicLibrary.SongView;
using LibraryViewType = YARG.Menu.MusicLibrary.ViewType;

namespace YARG.Menu.Career
{
    /// <summary>
    /// The song list of one career, laid out like the quick play music library: tiers are collapsible
    /// headers, songs use the library rows and the library sidebar shows the selected song.
    /// </summary>
    public class CareerMenu : ListMenu<LibraryViewType, LibrarySongView>
    {
        protected override int ExtraListViewPadding => 15;

        private const float RESET_HOLD_SECONDS = 1f;
        private const double PREVIEW_SCROLL_DELAY = .6;
        private const double PREVIEW_FADE_DURATION = 1.25;

        private static int _lastSelectedIndex;

        private CareerPreset _career;
        private CareerEvaluation _evaluation;
        private int _careerSaveId;

        private static CareerPreset _sessionCareer;

        /// <summary>The career that was opened last, null if none was.</summary>
        public static CareerPreset SessionCareer => _sessionCareer;

        private bool _progressDirty;

        // Static like _sessionCareer: the menu is rebuilt after every song, and folded tiers should stay folded.
        private static readonly HashSet<Guid> _collapsedTiers = new();

        /// <summary>The songs that couldn't be played yet when the last song was started, to tell which ones it opened.</summary>
        private static readonly HashSet<Guid> _lockedSongs = new();

        /// <summary>The progress when the last song was started, to tell which tiers it finished.</summary>
        private static CareerEvaluation _beforeSong;

        /// <summary>After those of the music library, which has the same kind of rows.</summary>
        private const int STORY_ID = 5;

        private CancellationTokenSource _backgroundCts;

        /// <summary>The picture of the selected tier, over the career's own background, if its set has pictures of tiers.</summary>
        private BaseGameBackground _tierPicture;

        private readonly PreviewPlayer _previewPlayer = new();
        private SongEntry _previewSong;
        private double _previewDelay;

        [SerializeField]
        private TextMeshProUGUI _headerText;
        [SerializeField]
        private Sidebar _sidebar;
        [SerializeField]
        private TextMeshProUGUI _songCountText;
        [SerializeField]
        private TextMeshProUGUI _starCountText;
        [SerializeField]
        private LayoutElement _helpBarSpacer;
        [SerializeField]
        private RawImage _bgImage;
        /// <summary>Darkens the pictures of the tiers further behind the songs, up to the sidebar.</summary>
        [SerializeField]
        private Image _listShade;
        [SerializeField]
        private RawImage _videoTexture;

        private VideoPlayer   _videoPlayer;
        private VideoPlayerSampleConsumer _videoPlayerConsumer;
        private RenderTexture _renderTex;

        private bool _videoPlaying;
        private bool _videoPreparePending;

        private UniTaskCompletionSource<bool> _videoStopped;

        protected override void Awake()
        {
            base.Awake();

            _sidebar.Initialize(this);

            _tierPicture = BaseGameBackground.Create(transform, 0.73f, null);
            _tierPicture.transform.SetSiblingIndex(_bgImage.transform.GetSiblingIndex() + 1);

            PlayerContainer.PlayerAdded += OnPlayersChanged;
            PlayerContainer.PlayerRemoved += OnPlayersChanged;
        }

        protected override void OnEnable()
        {
            base.OnEnable();

            SetMenuNavigation();

            // Coming back without having finished the set
            if (Setlist.IsPlaying)
                Setlist.Reset();

            // Leave room for the help bar (and the overshell join strip) like the music library does.
            float helpBarHeight = ((RectTransform) HelpBar.Instance.transform).rect.height;
            _helpBarSpacer.preferredHeight = helpBarHeight +
                OvershellStrip.JOIN_STRIP_HEIGHT;

            _previewDelay = 0;
            _sidebar.SetDifficultiesVisible(true);

            // TODO: Consider whether _career and _sessionCareer should be static
            if (_career is null)
            {
                if (_sessionCareer != null)
                {
                    Initialize(_sessionCareer, LoadProgress(_sessionCareer));
                }
            }
            else
            {
                ReloadStaleProgress();

                bool backgroundLoadWasInterrupted = _backgroundCts is null && _loadedBackground == null;
                if (backgroundLoadWasInterrupted)
                {
                    StartBackgroundLoad(_career);
                }
            }

            SelectedIndex = _lastSelectedIndex;
            _sidebar.UpdateSidebar(true);
            CheckUnlocks();
        }

        protected override void OnDisable()
        {
            base.OnDisable();

            StopVideo();
            StopPreview();
            _sidebar.SetDifficultiesVisible(false);

            Navigator.Instance.PopScheme();

            _backgroundCts?.Cancel();
            _backgroundCts?.Dispose();
            _backgroundCts = null;
        }

        private void OnDestroy()
        {
            PlayerContainer.PlayerAdded -= OnPlayersChanged;
            PlayerContainer.PlayerRemoved -= OnPlayersChanged;
            _previewPlayer.Dispose();
        }

        protected override void OnSelectedIndexChanged()
        {
            base.OnSelectedIndexChanged();

            _sidebar.UpdateSidebar();

            if (_career != null)
            {
                var picture = SetArtwork.GetCareerPicture(_career, Math.Max(0, SelectedTierIndex));
                _tierPicture.Show(picture);
                _listShade.enabled = picture != null;

                _sidebar.SetSeeThrough(picture != null);
                foreach (var row in GetComponentsInChildren<LibrarySongView>(true))
                    row.SetSeeThrough(picture != null);
            }

            var song = (CurrentSelection as CareerSongViewType)?.SongEntry;
            if (song != null && song == _previewSong)
            {
                return;
            }

            StopPreview();
            _previewSong = song;
            StartPreview(_previewDelay);

            // Only the first song after opening the menu previews immediately; while scrolling, wait.
            _previewDelay = PREVIEW_SCROLL_DELAY;
        }

        private void StartPreview(double delay)
        {
            float volume = SettingsManager.Settings.PreviewVolume.Value;
            if (_previewSong == null || volume == 0 || _videoPlaying)
            {
                return;
            }

            _ = _previewPlayer.StartPreview(_previewSong, volume, GlobalVariables.State.SongSpeed, delay,
                PREVIEW_FADE_DURATION, SettingsManager.Settings.CensorMatureContent.Value);
        }

        private void StopPreview()
        {
            _previewSong = null;
            _ = _previewPlayer.StopPreview();
        }

        private void SetMenuNavigation(bool pop = false)
        {
            if (pop)
            {
                Navigator.Instance.PopScheme();
            }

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
                // Shown on the sidebar's Play Song button instead of the help bar, as in the music library.
                new NavigationScheme.Entry(MenuAction.Green, "Menu.Common.Confirm",
                    () => CurrentSelection?.PrimaryButtonClick(), hide: true),
                new NavigationScheme.Entry(MenuAction.Yellow, "Menu.Career.Reset",
                    () => { }, // a tap does nothing, only holding resets
                    holdSeconds: RESET_HOLD_SECONDS,
                    onHoldHandler: ResetCareer),
                new NavigationScheme.Entry(MenuAction.Orange, "Menu.Career.PlayTier", PlayTier),
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back",
                    Back, hide: true),
            };
            if (BaseGameLibrary.AllowsManualUnlock(_career ?? _sessionCareer))
            {
                entries.Add(new NavigationScheme.Entry(MenuAction.Blue, "Menu.Career.UnlockTier",
                    () => { }, // a tap does nothing, only holding unlocks
                    holdSeconds: RESET_HOLD_SECONDS,
                    onHoldHandler: UnlockTier));
            }

            _ = Navigator.Instance.PushScheme(new NavigationScheme(entries, false));
        }

        /// <summary>
        /// Opens the highlighted row's tier without meeting its criteria, for careers whose file allows
        /// it. The unlock is saved like an earned one, so it lasts until the career is reset.
        /// </summary>
        private void UnlockTier()
        {
            int index = SelectedTierIndex;
            if (_career is null || index < 0 || index >= _career.Tiers.Count || ScoreContainer.Careers is null)
            {
                return;
            }

            var tier = _career.Tiers[index];
            if (_evaluation is not null && index < _evaluation.Tiers.Count && _evaluation.Tiers[index].Unlocked)
            {
                ToastManager.ToastInformation(Localize.Key("Menu.Career.AlreadyUnlocked"));
                return;
            }

            var profiles = GetProfiles();
            if (profiles.Count == 0)
            {
                ToastManager.ToastWarning(Localize.Key("Menu.Career.NoPlayers"));
                return;
            }

            var careers = ScoreContainer.Careers;
            int saveId = _careerSaveId > 0 ? _careerSaveId : careers.GetOrCreateSave(_career.Id, _career.Version, profiles);
            careers.MarkTierUnlocked(saveId, tier.Id, index);
            careers.MarkUnlockSeen(saveId, tier.Id);

            ApplyProgress(Evaluate(_career, saveId));
            RequestViewListUpdate();
            ToastManager.ToastSuccess(Localize.KeyFormat("Menu.Career.TierUnlocked", tier.Name));
        }

        /// <summary>The tier of the selected row, or -1.</summary>
        private int SelectedTierIndex => _career is null ? -1 :
            IndexOfTier(ViewList.Take(SelectedIndex + 1).OfType<CareerTierViewType>().LastOrDefault()?.Tier);

        /// <summary>
        /// Plays the whole tier of the selected row as one set. Songs that open after the ones before them, such as an encore,
        /// belong to it; the ones that need more stars don't.
        /// </summary>
        private void PlayTier()
        {
            int index = SelectedTierIndex;
            if (index < 0 || _evaluation is null || !_evaluation.Tiers[index].Unlocked)
            {
                ToastManager.ToastInformation(Localize.Key("Menu.Career.TierLocked"));
                return;
            }

            if (!CanStart(index, PlayTier))
                return;

            var songs = _career.Tiers[index].Songs;
            var set = Enumerable.Range(0, songs.Length)
                .Where(i => songs[i].SongEntry != null && (_evaluation.Tiers[index].Songs[i].Open || songs[i].OpensAfterSongs != null))
                .Select(i => CreateContext(index, i)).ToList();

            Setlist.Reset();
            foreach (var context in set)
            {
                context.Set = set;
                Setlist.Playlist.AddSong(context.Song);
            }

            // Songs hidden by the content rating settings don't resolve
            if (!Setlist.TryStart(out var first))
                return;

            OnSongPlayed();
            GlobalVariables.State.IsPractice = false;
            GlobalVariables.State.CurrentReplay = null;
            GlobalVariables.State.PlayingWithReplay = false;
            GlobalVariables.State.SetPlaybackSong(first, set.First(context => context.Song == first));
            MenuManager.Instance.PushMenu(MenuManager.Menu.DifficultySelect);
        }

        private CareerContext CreateContext(int tierIndex, int songIndex)
        {
            var tier = _career.Tiers[tierIndex];
            return new CareerContext
            {
                CareerId = _career.Id,
                TierId = tier.Id,
                TierIndex = tierIndex,
                VenueHint = tier.VenueHint,
                CareerSongId = tier.Songs[songIndex].Id,
                SongIndex = songIndex,
                Song = tier.Songs[songIndex].SongEntry,
                Instruments = _career.Instruments,
            };
        }

        /// <summary>
        /// Whether enough players are there, with a message if not. The story of the tier comes first if it is still new.
        /// </summary>
        /// <param name="start">Starts again after the story.</param>
        private bool CanStart(int tierIndex, Action start)
        {
            if (GetProfiles().Count < _career.MinPlayers)
            {
                ToastManager.ToastInformation(Localize.KeyFormat("Menu.Career.PlayersNeeded", _career.MinPlayers));
                return false;
            }

            if (!CareerStory.IsNew(_career, _evaluation, tierIndex, GetSeenStories()))
                return true;

            MarkStoriesSeen(new List<int> { tierIndex });
            ShowThenStart().Forget();
            return false;

            async UniTaskVoid ShowThenStart()
            {
                await ShowStory(CareerStory.GetStart(_career, tierIndex));
                if (this != null && isActiveAndEnabled)
                    start();
            }
        }

        private HashSet<Guid> GetSeenStories() => _careerSaveId > 0
            ? ScoreContainer.Careers.GetTierProgress(_careerSaveId).Where(tier => tier.CompletionBonusSeen).Select(tier => tier.TierId).ToHashSet()
            : new HashSet<Guid>();

        /// <summary>Remembers that these tiers have told their story, which starts the career if it wasn't yet.</summary>
        private void MarkStoriesSeen(List<int> tiers)
        {
            if (tiers.Count == 0)
                return;

            var careers = ScoreContainer.Careers;
            int saveId = _careerSaveId > 0 ? _careerSaveId : careers.GetOrCreateSave(_career.Id, _career.Version, GetProfiles());
            foreach (int tier in tiers)
                careers.MarkStorySeen(saveId, _career.Tiers[tier].Id, tier);
            ApplyProgress(Evaluate(_career, saveId));
        }

        private async UniTask ShowStory(List<CareerStory.Card> cards)
        {
            foreach (var card in cards)
            {
                await DialogManager.Instance.WaitUntilCurrentClosed();
                await DialogManager.Instance.ShowStory(card.Title, card.Text, SetArtwork.GetCareerPicture(_career, card.TierIndex))
                    .WaitUntilClosed();
            }
        }

        private static List<Guid> GetProfiles() => PlayerContainer.Players
            .Where(player => !player.SittingOut && !player.Profile.IsBot)
            .Select(player => player.Profile.Id)
            .ToList();

        public static string FormatCash(int amount) => ZString.Format("${0:N0}", amount);

        /// <summary>Asks whether to buy a tier or song, and does.</summary>
        /// <param name="tier">The tier to buy; null for a song.</param>
        private void Buy(string name, int price, Guid id, CareerTier tier = null)
        {
            if (GetProfiles().Count == 0)
            {
                ToastManager.ToastWarning(Localize.Key("Menu.Career.NoPlayers"));
                return;
            }

            int cash = _evaluation.Cash ?? 0;
            if (cash < price)
            {
                ToastManager.ToastInformation(Localize.KeyFormat("Menu.Career.TooExpensive", FormatCash(price - cash)));
                return;
            }

            var dialog = DialogManager.Instance.ShowMessage(Localize.KeyFormat("Menu.Career.BuyTitle", name),
                Localize.KeyFormat("Menu.Career.BuyMessage", FormatCash(price), FormatCash(cash)));
            dialog.ClearButtons();
            // First, because green presses the first button
            dialog.AddDialogButton("Menu.Career.Buy", MenuData.Colors.ConfirmButton, () =>
            {
                DialogManager.Instance.ClearDialog();

                var careers = ScoreContainer.Careers;
                int saveId = _careerSaveId > 0 ? _careerSaveId : careers.GetOrCreateSave(_career.Id, _career.Version, GetProfiles());
                careers.MarkBought(saveId, id);
                if (tier != null)
                {
                    careers.MarkTierUnlocked(saveId, id, IndexOfTier(tier));
                    careers.MarkUnlockSeen(saveId, id);
                }

                ApplyProgress(Evaluate(_career, saveId));
                RequestViewListUpdate();
                _sidebar.UpdateSidebar(true);
                ToastManager.ToastSuccess(Localize.KeyFormat("Menu.Career.Bought", name));
            });
            dialog.AddDialogButton("Menu.Common.Cancel", MenuData.Colors.CancelButton, DialogManager.Instance.ClearDialog);
        }

        private int IndexOfTier(CareerTier tier)
        {
            for (int i = 0; i < _career.Tiers.Count; i++)
            {
                if (_career.Tiers[i] == tier)
                    return i;
            }

            return -1;
        }

        private void SetVideoNavigation()
        {
            Navigator.Instance.PopScheme();
            _ = Navigator.Instance.PushScheme(new NavigationScheme(new()
            {
                new NavigationScheme.Entry(MenuAction.Green, "Menu.Common.Skip", StopVideo)
            }, false));
        }

        protected override List<LibraryViewType> CreateViewList()
        {
            var viewList = new List<LibraryViewType>();

            if (_career == null)
            {
                // Not initialized yet, so return an empty list
                return viewList;
            }

            _evaluation ??= Evaluate(_career, _careerSaveId);

            // Don't show bonus tier unless there are no more non-bonus tiers to unlock
            // TODO: This doesn't actually do what it says in the case where there are multiple bonus tiers
            //  after the last non-bonus tier
            var lastTierIndex = _career.Tiers.Count - 1;
            var nextLockedTier = _evaluation.Tiers.FirstOrDefault(tier =>
                !tier.Unlocked && (!tier.IsBonus || tier.TierIndex == lastTierIndex));

            for (var tierIndex = 0; tierIndex < _career.Tiers.Count; tierIndex++)
            {
                var tier = _career.Tiers[tierIndex];
                var result = _evaluation.Tiers[tierIndex];

                if (!result.Unlocked)
                {
                    // Tiers that don't simply follow the one before them all show what opens them.
                    if (result == nextLockedTier || tier.UnlockType != UnlockType.CompletionCount)
                    {
                        viewList.Add(new CareerTierViewType(tier, result, true, null, GetTierToFinish(tier),
                            result.Price == null ? null : () => Buy(tier.Name, result.Price.Value, tier.Id, tier)));
                    }

                    continue;
                }

                var collapsed = _collapsedTiers.Contains(tier.Id);
                viewList.Add(new CareerTierViewType(tier, result, collapsed, () => ToggleTier(tier.Id)));

                if (collapsed)
                {
                    continue;
                }

                var story = CareerStory.GetCards(_career, _evaluation, tierIndex);
                if (story.Count > 0)
                {
                    viewList.Add(new ButtonViewType(Localize.Key("Menu.Career.Story"), "MusicLibraryIcons[Playlists]",
                        () => ShowStory(story).Forget(), STORY_ID));
                }

                for (var songIndex = 0; songIndex < tier.Songs.Length; songIndex++)
                {
                    var song = tier.Songs[songIndex];
                    if (song.SongEntry is null)
                    {
                        viewList.Add(new MissingSongViewType(song, tier.Id, songIndex));
                        continue;
                    }

                    var context = CreateContext(tierIndex, songIndex);
                    viewList.Add(result.Songs[songIndex].Open
                        ? new CareerSongViewType(context, result.Songs[songIndex], OnSongPlayed,
                            () => CanStart(context.TierIndex, () => CurrentSelection?.PrimaryButtonClick()))
                        : new LockedSongViewType(context, song, result.Songs[songIndex],
                            () => Buy(song.SongEntry.Name.ToString(), result.Songs[context.SongIndex].Price.Value, song.Id)));
                }
            }

            return viewList;
        }

        /// <summary>The name of the tier that opens this one, without its number so the hint fits; null for other rules.</summary>
        private string GetTierToFinish(CareerTier tier) =>
            tier.UnlockType == UnlockType.TierFinished &&
            _career.Tiers.ElementAtOrDefault(tier.UnlockCriteria - 1) is { } other
                ? Regex.Replace(other.Name, @"^\d+\.\s*", "")
                : null;

        private void ToggleTier(Guid tierId)
        {
            if (!_collapsedTiers.Remove(tierId))
            {
                _collapsedTiers.Add(tierId);
            }

            // The header keeps its index (only rows after it change), so the selection stays on it.
            RequestViewListUpdate();
            _sidebar.UpdateSidebar(true);
        }

        /// <summary>
        /// Fills the bar above the list with the career's completed songs and earned stars.
        /// </summary>
        private void UpdateInfoHeader()
        {
            var totalSongs = _career.Tiers.Sum(tier => tier.Songs?.Length ?? 0);
            var completedSongs = _evaluation?.Tiers.Sum(tier => tier.CompletedSongs) ?? 0;
            var earnedStars = _evaluation?.Tiers.Sum(tier => tier.StarSum) ?? 0;

            var cash = _evaluation?.Cash is { } amount
                ? TextColorer.StyleString(FormatCash(amount), MenuData.Colors.HeaderSecondary, 700) + "    "
                : "";
            _songCountText.text = ZString.Concat(cash,
                TextColorer.StyleString(ZString.Format("{0:N0}", completedSongs), MenuData.Colors.HeaderSecondary, 500),
                " / ",
                TextColorer.StyleString(ZString.Format("{0:N0}", totalSongs), MenuData.Colors.HeaderTertiary, 600),
                " ",
                TextColorer.StyleString(totalSongs == 1 ? "SONG" : "SONGS", MenuData.Colors.HeaderTertiary, 600));

            _starCountText.text = ZString.Concat(
                TextColorer.StyleString(ZString.Format("{0}", earnedStars), MenuData.Colors.HeaderSecondary, 700),
                TextColorer.StyleString(ZString.Format(" / {0}", totalSongs * 5), MenuData.Colors.HeaderTertiary, 600));
        }

        public void Initialize(CareerPreset career, CareerEvaluation evaluation)
        {
            if (_sessionCareer is null || _sessionCareer.Id != career.Id)
            {
                // Row order is per-career (it depends on which tiers are unlocked), so the previous
                // career's index would select an unrelated song. The remembered position only needs to
                // survive within one career, to return to the song that was just played.
                _lastSelectedIndex = 0;
                _collapsedTiers.Clear();
            }

            _career = career;
            _sessionCareer = career;
            MenuManager.Instance.RefreshSetPicture();
            ApplyProgress(evaluation);

            _headerText.text = career.Name ?? string.Empty;

            _progressDirty = false;

            RequestViewListUpdate();
            StartBackgroundLoad(career);
        }

        public static bool HasActivePlayers()
        {
            return PlayerContainer.Players.Any(player => !player.SittingOut && !player.Profile.IsBot);
        }

        /// <summary>How many tiers the career has and how many are done, leaving out bonus tiers.</summary>
        /// <returns>
        /// Null for what is done while nobody is playing, and the <see cref="CareerEvaluation.CompletedOn"/>.
        /// </returns>
        public static (int? Done, int Total, Difficulty? CompletedOn) CountTiers(CareerPreset career)
        {
            var progress = HasActivePlayers() ? LoadProgress(career) : null;
            return (progress?.Tiers.Count(tier => !tier.IsBonus && tier.Passed), career.Tiers.Count(tier => !tier.IsBonus),
                progress?.CompletedOn);
        }

        public static CareerEvaluation LoadProgress(CareerPreset career)
        {
            return Evaluate(career, FindSaveId(career));
        }

        public static int FindSaveId(CareerPreset career)
        {
            if (ScoreContainer.Careers is null)
            {
                YargLogger.LogError("Career: score database is not initialized, cannot resolve career save.");
                return 0;
            }

            var profiles = PlayerContainer.Players.Where(player => !player.SittingOut && !player.Profile.IsBot)
                                                 .Select(player => player.Profile.Id)
                                                 .ToList();
            if (profiles.Count == 0)
            {
                YargLogger.LogFormatError("Career: No active players for career '{0}'.",
                    career?.Name);
                return 0;
            }

            var save = ScoreContainer.Careers.FindActiveSaveForProfiles(career.Id, profiles);
            return save?.Id ?? 0;
        }

        public static CareerEvaluation Evaluate(CareerPreset career, int careerSaveId)
        {
            var snapshot = careerSaveId > 0 && ScoreContainer.Careers is not null
                ? ScoreContainer.Careers.LoadProgressSnapshot(careerSaveId)
                : new CareerProgressSnapshot { CareerSaveId = careerSaveId };

            snapshot.CareerSaveId = careerSaveId;
            return CareerEvaluation.Evaluate(career, snapshot);
        }

        private void ApplyProgress(CareerEvaluation evaluation)
        {
            _evaluation = evaluation;
            _careerSaveId = evaluation?.CareerSaveId ?? 0;

            if (_career != null)
            {
                UpdateInfoHeader();
            }
        }

        private void OnSongPlayed()
        {
            _lastSelectedIndex = SelectedIndex;
            _progressDirty = true;
            _beforeSong = _evaluation;

            _lockedSongs.Clear();
            _lockedSongs.UnionWith(_evaluation.Tiers.Where(tier => tier.Unlocked).SelectMany(tier => tier.Songs)
                .Where(song => !song.Open).Select(song => song.CareerSongId));
        }

        private void OnPlayersChanged(YargPlayer player)
        {
            _progressDirty = true;

            if (isActiveAndEnabled)
            {
                ReloadStaleProgress();
            }
        }

        private void ReloadStaleProgress()
        {
            // If everyone sat out, there's no save to load, so keep showing the current progress
            // and reload it once someone is playing again.
            if (_career is null || !_progressDirty || !HasActivePlayers())
            {
                return;
            }

            _progressDirty = false;
            ApplyProgress(LoadProgress(_career));
            RequestViewListUpdate();
        }

        private void ResetCareer()
        {
            if (_career is null)
            {
                return;
            }

            if (_careerSaveId <= 0)
            {
                ToastManager.ToastInformation(Localize.Key("Menu.Career.NothingToReset"));
                return;
            }

            ScoreContainer.Careers?.SoftDeleteSave(_careerSaveId);

            ApplyProgress(Evaluate(_career, 0));
            _lastSelectedIndex = 0;
            SelectedIndex = 0;
            RequestViewListUpdate();

            ToastManager.ToastSuccess(Localize.Key("Menu.Career.ResetDone"));
        }

        private void CheckUnlocks()
        {
            var careers = ScoreContainer.Careers;
            if (_career is null || careers is null || !HasActivePlayers())
            {
                return;
            }

            // Tier 0 is unlocked from the start, so it never has an unlock to present.
            var fresh = careers.GetTierProgress(_careerSaveId)
                .Where(progress => progress.IsUnlocked && !progress.UnlockSeen && progress.TierIndex > 0)
                .OrderBy(progress => progress.TierIndex)
                .ToList();

            // A tier that was open from the start is no news.
            var tiers = fresh.Select(progress => _career.Tiers.FirstOrDefault(t => t.Id == progress.TierId))
                .Where(tier => tier is not { UnlockCriteria: 0 }).ToList();
            var songs = _evaluation.Tiers.Where(tier => tier.Unlocked)
                .SelectMany(tier => tier.Songs.Where(song => song.Open && !song.Completed && _lockedSongs.Contains(song.CareerSongId))
                    .Select(song => _career.Tiers[tier.TierIndex].Songs[song.SongIndex]))
                .Where(song => song.SongEntry != null).ToList();
            _lockedSongs.Clear();

            foreach (var progress in fresh)
            {
                careers.MarkUnlockSeen(_careerSaveId, progress.TierId);
            }

            // Not with the progress of other players, who joined or left since
            var closings = _beforeSong != null && (_beforeSong.CareerSaveId == 0 || _beforeSong.CareerSaveId == _careerSaveId)
                ? CareerStory.GetClosings(_career, _beforeSong, _evaluation)
                : new List<CareerStory.Card>();
            _beforeSong = null;
            var next = CareerStory.GetNext(_career, _evaluation, GetSeenStories(),
                tiers.Where(tier => tier != null).Select(tier => tier.Id).ToList());
            MarkStoriesSeen(next);

            HandleUnlockDisplay(closings, songs, tiers, next.SelectMany(tier => CareerStory.GetStart(_career, tier)).ToList()).Forget();
        }

        private static string GetUnlockText(CareerTier tier)
        {
            if (!string.IsNullOrWhiteSpace(tier?.CustomUnlockText))
            {
                return tier.CustomUnlockText;
            }

            var tierName = tier?.Name ?? Localize.Key("Menu.Career.UnknownTier");
            return Localize.KeyFormat("Menu.Career.UnlockMessage", tierName);
        }

        private async UniTaskVoid HandleUnlockDisplay(List<CareerStory.Card> closings, List<CareerSong> songs, List<CareerTier> tiers,
            List<CareerStory.Card> stories)
        {
            await ShowStory(closings);

            foreach (var song in songs)
            {
                var title = Localize.Key(song.IsEncore ? "Menu.Career.EncoreTitle" : "Menu.Career.SongUnlockTitle");
                var text = Localize.KeyFormat("Menu.Career.SongUnlockMessage", song.SongEntry.Name.ToString(), song.SongEntry.Artist.ToString());
                await DialogManager.Instance.ShowMessage(title, text).WaitUntilClosed();
            }

            foreach (var tier in tiers)
            {
                await ShowUnlockDisplay(tier);
            }

            await ShowStory(stories);
        }

        private async UniTask ShowUnlockDisplay(CareerTier tier)
        {
            var folder = GetCareerContentFolder(_career);
            var mediaFilename = tier?.MediaFilename?.Name;
            var text = GetUnlockText(tier);

            if (tier?.CompletionBonus == CompletionBonusType.Image)
            {
                if (!string.IsNullOrEmpty(folder) && !string.IsNullOrEmpty(mediaFilename))
                {
                    var path = Path.Combine(folder, mediaFilename);
                    if (File.Exists(path))
                    {
                        await DialogManager.Instance.ShowImageDialog(Localize.Key("Menu.Career.UnlockTitle"), text, path).WaitUntilClosed();
                        return;
                    }
                }
            }

            if (tier?.CompletionBonus == CompletionBonusType.Video)
            {
                if (!string.IsNullOrEmpty(folder) && !string.IsNullOrEmpty(mediaFilename))
                {
                    var file = Path.Combine(folder, mediaFilename);
                    if (File.Exists(file))
                    {
                        await PlayVideo(file);
                    }
                }
            }

            await DialogManager.Instance.ShowMessage(Localize.Key("Menu.Career.UnlockTitle"), text).WaitUntilClosed();
        }

        private void StartBackgroundLoad(CareerPreset career)
        {
            _backgroundCts?.Cancel();
            _backgroundCts?.Dispose();
            _backgroundCts = null;

            SetBackground(null);

            var folder = GetCareerContentFolder(career);
            var backgroundImageName = career.BackgroundImageName?.Name;

            if (string.IsNullOrEmpty(folder) || string.IsNullOrWhiteSpace(backgroundImageName))
            {
                // TODO: fall back to default career art once a default exists; until then no art is
                //  better than a blank stretched placeholder.
                return;
            }

            _backgroundCts = new CancellationTokenSource();

            var file = Path.Combine(folder, backgroundImageName);
            if (!File.Exists(file))
            {
                YargLogger.LogFormatWarning<string, string, string>(
                    "Career: background image `{0}` for career '{1}' was not found in `{2}`.",
                    backgroundImageName, career.Name, folder);
                return;
            }

            LoadBackground(career.Id, file, _backgroundCts.Token).Forget();
        }

        private static string GetCareerContentFolder(CareerPreset career)
        {
            if (career == null)
            {
                return null;
            }

            return BaseGameLibrary.GetCareerFolder(career) ?? (career.DefaultPreset
                ? Path.Combine(PathHelper.StreamingAssetsPath, "career", career.Id.ToString())
                : career.GetExtraContentFolder());
        }

        private async UniTask LoadBackground(Guid careerId, string file, CancellationToken token)
        {
            Texture2D texture;
            try
            {
                // Decoding goes through the native image library, so keep it off the main thread.
                using var image = await UniTask.RunOnThreadPool(() => YARGImage.Load(file));
                if (image is null)
                {
                    YargLogger.LogFormatWarning("Career: failed to load background image `{0}`.", file);
                    return;
                }

                texture = image.LoadTexture(true);
            }
            catch (Exception e)
            {
                YargLogger.LogFormatWarning<string, string>(
                    "Career: could not decode background image `{0}`: {1}", file, e.Message);
                return;
            }

            // The rows, the career, or the whole menu may have changed while this was decoding.
            if (token.IsCancellationRequested || _career == null || _career.Id != careerId)
            {
                Destroy(texture);
                return;
            }

            SetBackground(texture);
        }

        private Texture2D _loadedBackground;

        private void SetBackground(Texture2D texture)
        {
            if (_bgImage == null)
            {
                return;
            }

            // Only textures this menu created are destroyed - the prefab's own reference is not ours
            // to free.
            if (_loadedBackground != null && _loadedBackground != texture)
            {
                Destroy(_loadedBackground);
            }

            _loadedBackground = texture;
            _bgImage.texture = texture;
            _bgImage.enabled = texture != null;

            if (texture != null)
            {
                // Decoded textures come out flipped.
                _bgImage.uvRect = new Rect(0, 0, 1, -1);

                // The backdrop envelopes the whole screen, so it needs the art's own proportions.
                _bgImage.GetComponent<AspectRatioFitter>().aspectRatio = (float) texture.width / texture.height;
            }

            _bgImage.gameObject.SetActive(texture != null);
        }

        private UniTask<bool> PlayVideo(string path)
        {
            // TODO: This also needs to reset the navigation scheme such that the only button is green, labeled skip

            StopPreview();

            if (_videoPlayer == null)
            {
                _videoPlayer = gameObject.AddComponent<VideoPlayer>();
                _videoPlayer.playOnAwake = false;
                _videoPlayer.renderMode = VideoRenderMode.RenderTexture;
                _videoPlayer.targetTexture = _videoTexture.texture as RenderTexture;
                _videoPlayer.audioOutputMode = VideoAudioOutputMode.APIOnly;
                _videoPlayer.prepareCompleted += OnVideoPrepared;
                _videoPlayer.loopPointReached += OnVideoEnd;
            }

            if (!_videoPlaying)
            {
                _videoPlayer.url = path;
                _videoPreparePending = true;
                _videoPlayer.Prepare();
                _videoPlaying = true;
            }

            _videoStopped = new UniTaskCompletionSource<bool>();

            SetVideoNavigation();

            return _videoStopped.Task;
        }

        private void OnVideoPrepared(VideoPlayer player)
        {
            if (!_videoPreparePending)
            {
                return;
            }

            _videoPreparePending = false;

            if (_renderTex == null)
            {
                _renderTex = new RenderTexture((int) player.width, (int) player.height, 0, RenderTextureFormat.ARGB32);
                _videoPlayer.targetTexture = _renderTex;
                _videoTexture.texture = _renderTex;
            }

            _videoPlayerConsumer?.Dispose();
            _videoPlayerConsumer = new VideoPlayerSampleConsumer(player);
            _videoPlayerConsumer.Initialize();

            _videoPlayer.Play();
            _videoTexture.gameObject.SetActive(true);
        }

        private void OnVideoEnd(VideoPlayer player)
        {
            StopVideo();
        }

        private void StopVideo()
        {
            _videoPreparePending = false;
            _videoPlayerConsumer?.Dispose();
            _videoPlayerConsumer = null;

            if (_videoPlayer != null)
            {
                _videoPlayer.Stop();
                _videoTexture.gameObject.SetActive(false);
                _videoPlaying = false;
            }

            if (_renderTex != null)
            {
                _renderTex.Release();
                _renderTex = null;
                _videoTexture.texture = null;
            }

            SetMenuNavigation(true);
            _videoStopped?.TrySetResult(false);
        }

        private void Back()
        {
            if (_videoPlaying)
            {
                StopVideo();
                return;
            }

            MenuManager.Instance.PopMenu();
        }
    }
}