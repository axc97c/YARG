using System;
using System.Collections.Generic;
using Cysharp.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Audio;
using YARG.Challenges;
using YARG.Core.Input;
using YARG.Core.Song;
using YARG.Helpers;
using YARG.Localization;
using YARG.Menu.BaseGame;
using YARG.Menu.Data;
using YARG.Menu.ListMenu;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Navigation;
using YARG.Menu.Overshell;
using YARG.Menu.Persistent;
using YARG.Player;
using YARG.Scores;
using YARG.Settings;
using LibrarySongView = YARG.Menu.MusicLibrary.SongView;
using LibraryViewType = YARG.Menu.MusicLibrary.ViewType;

namespace YARG.Menu.Challenges
{
    /// <summary>
    /// The songs of one challenge, laid out like the quick play music library, with the goal and progress above
    /// them. Songs started here count towards the challenge.
    /// </summary>
    public class ChallengeMenu : ListMenu<LibraryViewType, LibrarySongView>
    {
        protected override int ExtraListViewPadding => 15;

        private const float RESTART_HOLD_SECONDS = 1f;
        private const double PREVIEW_SCROLL_DELAY = .6;
        private const double PREVIEW_FADE_DURATION = 1.25;

        // Static because the menu is rebuilt after every song.
        private static Challenge _challenge;
        /// <summary>The song last started from here. Not used in runs played in order, which go to the next song.</summary>
        private static int? _lastSelectedIndex;
        /// <summary>
        /// Runs given up with "Restart run". The page acts as if they don't exist; the next song started begins
        /// a new run, which takes their place in the database.
        /// </summary>
        private static readonly HashSet<int> _abandonedRuns = new();

        /// <summary>Null when nobody has joined.</summary>
        private ChallengeStatus _status;
        private ChallengeProgress _progress;
        private NavigationScheme _navigation;
        private BaseGameBackground _background;

        private readonly PreviewPlayer _previewPlayer = new();
        private SongEntry _previewSong;
        private double _previewDelay;

        [SerializeField]
        private TextMeshProUGUI _headerText;
        [SerializeField]
        private TextMeshProUGUI _infoText;
        [SerializeField]
        private Sidebar _sidebar;
        [SerializeField]
        private TextMeshProUGUI _songCountText;
        [SerializeField]
        private TextMeshProUGUI _starCountText;
        [SerializeField]
        private LayoutElement _helpBarSpacer;

        /// <summary>The songs are played in the listed order, unlike in an open challenge or a timed run.</summary>
        private static bool IsOrdered => _challenge.Limits.Run && _challenge.Limits.Minutes == null;

        private bool IsRunUnderWay => _status is { CanContinue: true };

        public static void Open(Challenge challenge)
        {
            _challenge = challenge;
            _lastSelectedIndex = null;
            MenuManager.Instance.PushMenu(MenuManager.Menu.Challenge);
        }

        /// <summary><paramref name="status"/>, without its run if the player chose to restart it.</summary>
        public static ChallengeStatus HideAbandonedRun(Challenge challenge, ChallengeStatus status)
        {
            if (status.Run == null || !_abandonedRuns.Contains(status.Run.Id))
            {
                return status;
            }

            return new ChallengeStatus
            {
                Progress = ChallengeProgress.Evaluate(challenge, Array.Empty<ChallengeAttempt>()),
                Attempts = status.Attempts,
                CompletedAt = status.CompletedAt,
            };
        }

        protected override void Awake()
        {
            base.Awake();
            _sidebar.Initialize(this);
            _background = BaseGameBackground.Create(transform, 0.85f);
        }

        protected override void OnEnable()
        {
            base.OnEnable();

            SetMenuNavigation();

            // Leave room for the help bar (and the overshell join strip) like the music library does.
            float helpBarHeight = ((RectTransform) HelpBar.Instance.transform).rect.height;
            _helpBarSpacer.preferredHeight = helpBarHeight +
                (MenuManager.IsOvershellEverywhere ? OvershellMenu.JOIN_STRIP_HEIGHT : 0f);

            _previewDelay = 0;
            _sidebar.SetDifficultiesVisible(true);
            _headerText.text = ChallengeText.GetTitle(_challenge);
            _background.Show(ChallengeListMenu.GetBackground(_challenge));

            PlayerContainer.PlayerAdded += OnPlayersChanged;
            PlayerContainer.PlayerRemoved += OnPlayersChanged;

            Reload();
            SelectedIndex = IsOrdered ? Math.Max(_progress.NextSong, 0) : _lastSelectedIndex ?? 0;
            _sidebar.UpdateSidebar(true);
        }

        protected override void OnDisable()
        {
            base.OnDisable();

            PlayerContainer.PlayerAdded -= OnPlayersChanged;
            PlayerContainer.PlayerRemoved -= OnPlayersChanged;

            StopPreview();
            _sidebar.SetDifficultiesVisible(false);
            Navigator.Instance?.PopScheme();
        }

        private void OnDestroy()
        {
            _previewPlayer.Dispose();
        }

        private void SetMenuNavigation()
        {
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
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back",
                    () => MenuManager.Instance.PopMenu(), hide: true),
            };
            if (_challenge.Limits.Run)
            {
                entries.Add(new NavigationScheme.Entry(MenuAction.Yellow, "Menu.Challenges.Restart",
                    () => { }, // a tap does nothing, only holding restarts
                    holdSeconds: RESTART_HOLD_SECONDS,
                    onHoldHandler: RestartRun));
            }

            _navigation = new NavigationScheme(entries, false);
            _ = Navigator.Instance.PushScheme(_navigation);
        }

        private void OnPlayersChanged(YargPlayer _)
        {
            Reload();
            _sidebar.UpdateSidebar(true);
        }

        /// <summary>Reads the player's progress and shows it.</summary>
        private void Reload()
        {
            var player = ChallengeContext.Player;
            _status = player == null
                ? null
                : HideAbandonedRun(_challenge, ChallengeTracker.GetStatus(_challenge, player.Profile.Id));
            _progress = _status?.Progress ?? ChallengeProgress.Evaluate(_challenge, Array.Empty<ChallengeAttempt>());

            _navigation.SetActionDisabled(MenuAction.Yellow, !IsRunUnderWay);
            HelpBar.Instance.RefreshDisabledActions(_navigation);

            UpdateInfo();
            RequestViewListUpdate();
        }

        private void UpdateInfo()
        {
            _infoText.text = string.Join("\n",
                _challenge.Description,
                ChallengeText.GetGoal(_challenge),
                ChallengeText.GetState(_challenge, _status, DateTime.Now),
                ChallengeText.GetRunState(_challenge, _status));

            var limits = _challenge.Limits;
            int songs = _challenge.Songs.Count;
            // For a 5-star goal only those songs count.
            int done = limits.FiveStarSongs != null ? _progress.FiveStarSongs : ChallengeText.CountDone(_progress);
            int total = limits.FiveStarSongs ?? songs;
            string label = limits.FiveStarSongs != null ? "5-STAR SONGS" : songs == 1 ? "SONG" : "SONGS";

            _songCountText.text = ZString.Concat(
                TextColorer.StyleString(ZString.Format("{0:N0}", done), MenuData.Colors.HeaderSecondary, 500),
                TextColorer.StyleString(ZString.Format(" / {0:N0} {1}", total, label), MenuData.Colors.HeaderTertiary, 600));

            _starCountText.text = ZString.Concat(
                TextColorer.StyleString(ZString.Format("{0}", _progress.Stars), MenuData.Colors.HeaderSecondary, 700),
                TextColorer.StyleString(ZString.Format(" / {0}", limits.Stars ?? songs * 5),
                    MenuData.Colors.HeaderTertiary, 600));
        }

        protected override List<LibraryViewType> CreateViewList()
        {
            var viewList = new List<LibraryViewType>();

            // The base class asks for the rows once before any progress has been read.
            if (_progress == null)
            {
                return viewList;
            }

            for (int i = 0; i < _challenge.Songs.Count; i++)
            {
                int index = i;
                viewList.Add(new ChallengeSongViewType(_challenge.Songs[i].Entry, i, IsOrdered ? i + 1 : 0,
                    _progress.SongStars[i], GetSongState(i), () => PlaySong(index)));
            }

            return viewList;
        }

        private ChallengeSongViewType.State GetSongState(int index)
        {
            if (IsRunUnderWay)
            {
                if (IsOrdered ? index < _progress.NextSong : _progress.SongStars[index] != null)
                {
                    return ChallengeSongViewType.State.Done;
                }

                return !IsOrdered || index == _progress.NextSong
                    ? ChallengeSongViewType.State.Playable
                    : ChallengeSongViewType.State.Locked;
            }

            return !IsOrdered || index == 0
                ? ChallengeSongViewType.State.Playable
                : ChallengeSongViewType.State.Locked;
        }

        private void PlaySong(int index)
        {
            if (MenuManager.NeedsPlayers)
            {
                return;
            }

            // The player may have switched profiles since the progress was read, and a run belongs to one profile.
            Reload();

            if (GetSongState(index) != ChallengeSongViewType.State.Playable)
            {
                ToastManager.ToastInformation(
                    !IsRunUnderWay ? Localize.Key("Menu.Challenges.RunStartsAtFirst")
                    : IsOrdered ? Localize.KeyFormat("Menu.Challenges.SongIsNext", _progress.NextSong + 1)
                    : Localize.Key("Menu.Challenges.AlreadyDone"));
                return;
            }

            _lastSelectedIndex = index;

            // Still set after leaving the practice library.
            GlobalVariables.State.IsPractice = false;

            if (IsRunUnderWay)
            {
                ChallengeContext.ContinueRun(_challenge, _status.Run, index);
                return;
            }

            GlobalVariables.State.SetPlaybackSong(_challenge.Songs[index].Entry, challenge: new ChallengeContext
            {
                Challenge = _challenge,
                SongIndex = index,
            });
            MenuManager.Instance.PushMenu(MenuManager.Menu.DifficultySelect);
        }

        private void RestartRun()
        {
            if (!IsRunUnderWay)
            {
                return;
            }

            _abandonedRuns.Add(_status.Run.Id);
            Reload();
            SelectedIndex = 0;
            ToastManager.ToastSuccess(Localize.Key("Menu.Challenges.RestartDone"));
        }

        protected override void OnSelectedIndexChanged()
        {
            base.OnSelectedIndexChanged();

            _sidebar.UpdateSidebar();

            var song = (CurrentSelection as ChallengeSongViewType)?.SongEntry;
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
            if (_previewSong == null || volume == 0)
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
    }
}
