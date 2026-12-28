using System;
using System.Collections.Generic;
using System.Linq;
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

        private static readonly Color COMPLETED_COLOR = new(0.02f, 0.3f, 0.18f);

        // Static because the menu is rebuilt after every song.
        private static Challenge _challenge;
        /// <summary>The row of the song last started. Not used in runs played in order, which go to the next song.</summary>
        private static int? _lastSelectedIndex;
        /// <summary>The goals of a checklist whose songs are shown.</summary>
        private static readonly HashSet<int> _openGoals = new();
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
        [SerializeField]
        private TextMeshProUGUI _completedText;
        [SerializeField]
        private Image _statusBar;
        [SerializeField]
        private Sprite _starSprite;
        [SerializeField]
        private Sprite _laurelSprite;

        private Sprite _statusBarSprite;
        /// <summary>Null unless it is showing.</summary>
        private ChallengeCompleteScreen _completeScreen;

        /// <summary>The songs are played in the listed order, unlike in an open challenge or a timed run.</summary>
        private static bool IsOrdered => _challenge.Limits.Run && _challenge.Limits.Minutes == null;

        private bool IsRunUnderWay => _status is { CanContinue: true };

        public static void Open(Challenge challenge)
        {
            _challenge = challenge;
            _lastSelectedIndex = null;
            _openGoals.Clear();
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
                CompletedOn = status.CompletedOn,
            };
        }

        protected override void Awake()
        {
            base.Awake();
            _sidebar.Initialize(this);
            _statusBarSprite = _statusBar.sprite;
            _background = BaseGameBackground.Create(transform, 0.85f);
        }

        protected override void OnEnable()
        {
            base.OnEnable();

            SetMenuNavigation();

            // Leave room for the help bar (and the overshell join strip) like the music library does.
            float helpBarHeight = ((RectTransform) HelpBar.Instance.transform).rect.height;
            _helpBarSpacer.preferredHeight = helpBarHeight +
                OvershellStrip.JOIN_STRIP_HEIGHT;

            _previewDelay = 0;
            _sidebar.SetDifficultiesVisible(true);
            _headerText.text = ChallengeText.GetTitle(_challenge);
            _background.Show(ChallengeListMenu.GetBackground(_challenge));

            PlayerContainer.PlayerAdded += OnPlayersChanged;
            PlayerContainer.PlayerRemoved += OnPlayersChanged;

            Reload();
            SelectedIndex = IsOrdered ? Math.Max(_progress.NextSong, 0) : _lastSelectedIndex ?? 0;
            _sidebar.UpdateSidebar(true);

            if (ChallengeTracker.JustCompleted == _challenge && _status != null)
            {
                Congratulate();
            }
        }

        private void Congratulate()
        {
            ChallengeTracker.JustCompleted = null;
            StopPreview();
            _sidebar.SetDifficultiesVisible(false); // drawn above everything else on the page
            _completeScreen = ChallengeCompleteScreen.Show(transform, _headerText, _infoText, _starSprite, _laurelSprite,
                ChallengeText.GetTitle(_challenge),
                ChallengeText.GetCongratulations(_challenge, _status,
                    ChallengeTracker.CountCompleted(ChallengeContext.Player.Profile.Id)),
                ChallengeListMenu.GetBackground(_challenge), () =>
                {
                    _completeScreen = null;
                    _sidebar.SetDifficultiesVisible(true);
                    OnSelectedIndexChanged(); // starts the preview that was held back
                });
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
            if (_challenge.Limits.Run && !_challenge.Limits.OneShot)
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
            bool completed = _status?.CompletedAt != null;
            _completedText.text = completed
                ? TextColorer.AddDifficulty(Localize.Key("Menu.Challenges.Status.Completed"), _status.CompletedOn)
                : string.Empty;
            // The normal bar is a blue picture, which can't be tinted green.
            _statusBar.sprite = completed ? null : _statusBarSprite;
            _statusBar.color = completed ? COMPLETED_COLOR : Color.white;
            var doneColor = completed ? MenuData.Colors.BrightText : MenuData.Colors.HeaderSecondary;
            var totalColor = completed ? MenuData.Colors.BrightText : MenuData.Colors.HeaderTertiary;

            _infoText.text = string.Join("\n",
                _challenge.Description,
                ChallengeText.GetGoal(_challenge),
                ChallengeText.GetState(_challenge, _status, DateTime.Now),
                ChallengeText.GetRunState(_challenge, _status));

            var limits = _challenge.Limits;
            int songs = _challenge.Songs.Count;
            // For a 5-star goal or a checklist only what the goal asks for counts.
            var (done, total, label) = limits switch
            {
                { FiveStarSongs: { } fiveStarSongs } => (_progress.FiveStarSongs, fiveStarSongs, "5-STAR SONGS"),
                { Goals: { } goals }                 => (_progress.GoalCount, goals, "GOALS"),
                _ => (ChallengeText.CountDone(_progress), songs,
                    _challenge.IsSpeedLadder ? "SPEEDS" : _challenge.HasRounds ? "ROUNDS" : songs == 1 ? "SONG" : "SONGS"),
            };

            _songCountText.text = ZString.Concat(
                TextColorer.StyleString(ZString.Format("{0:N0}", done), doneColor, 500),
                TextColorer.StyleString(ZString.Format(" / {0:N0} {1}", total, label), totalColor, 600));

            _starCountText.text = ZString.Concat(
                TextColorer.StyleString(ZString.Format("{0}", _progress.Stars), doneColor, 700),
                // The stars of all the songs a checklist offers would be no target.
                limits.Goals != null ? string.Empty
                    : TextColorer.StyleString(ZString.Format(" / {0}", limits.Stars ?? songs * 5),
                        totalColor, 600));
        }

        protected override List<LibraryViewType> CreateViewList()
        {
            var viewList = new List<LibraryViewType>();

            // The base class asks for the rows once before any progress has been read.
            if (_progress == null)
            {
                return viewList;
            }

            if (_challenge.Limits.Goals == null)
            {
                AddSongs(Enumerable.Range(0, _challenge.Songs.Count));
                return viewList;
            }

            for (int i = 0; i < _challenge.Goals.Count; i++)
            {
                int index = i;
                var goal = _challenge.Goals[i];
                var songs = goal.Songs ?? Enumerable.Range(0, _challenge.Songs.Count).ToList();
                bool open = _openGoals.Contains(i);
                viewList.Add(new ChallengeGoalViewType(goal, songs.Select(song => _challenge.Songs[song].Entry).ToArray(),
                    _progress.GoalsDone[i], !open, () => ToggleGoal(index)));
                if (open)
                {
                    AddSongs(songs);
                }
            }

            return viewList;

            void AddSongs(IEnumerable<int> songs)
            {
                foreach (int index in songs)
                {
                    int row = viewList.Count;
                    viewList.Add(new ChallengeSongViewType(_challenge.Songs[index], row, IsOrdered ? index + 1 : 0,
                        _progress.BestAttempts[index], GetSongState(index), () => PlaySong(index, row)));
                }
            }
        }

        private void ToggleGoal(int index)
        {
            if (!_openGoals.Remove(index))
            {
                _openGoals.Add(index);
            }

            // The header keeps its index (only rows after it change), so the selection stays on it.
            RequestViewListUpdate();
            _sidebar.UpdateSidebar(true);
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

            return (!IsOrdered || index == 0) && _status?.IsUsedUp(_challenge) != true
                ? ChallengeSongViewType.State.Playable
                : ChallengeSongViewType.State.Locked;
        }

        /// <summary>
        /// Whether the player can begin <paramref name="challenge"/> from its difficulty select screen. False if they
        /// have a run under way or no attempt left, which this page only knew if they had joined before it.
        /// </summary>
        public static bool CanBegin(Challenge challenge)
        {
            var status = HideAbandonedRun(challenge,
                ChallengeTracker.GetStatus(challenge, ChallengeContext.Player.Profile.Id));
            return !status.CanContinue && !status.IsUsedUp(challenge);
        }

        private void PlaySong(int index, int row)
        {
            // The player may have switched profiles since the progress was read, and a run belongs to one profile.
            Reload();

            if (GetSongState(index) != ChallengeSongViewType.State.Playable)
            {
                ToastManager.ToastInformation(
                    _status?.IsUsedUp(_challenge) == true ? Localize.Key("Menu.Challenges.Run.UsedUp")
                    : !IsRunUnderWay ? Localize.Key("Menu.Challenges.RunStartsAtFirst")
                    : IsOrdered ? Localize.KeyFormat("Menu.Challenges.SongIsNext", _progress.NextSong + 1)
                    : Localize.Key("Menu.Challenges.AlreadyDone"));
                return;
            }

            _lastSelectedIndex = row;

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
            if (_previewSong == null || volume == 0 || _completeScreen != null)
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
