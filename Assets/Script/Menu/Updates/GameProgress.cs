using System;
using System.IO;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using RockHero.Sync;
using YARG.Achievements;
using YARG.Challenges;
using YARG.Core.Logging;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Persistent;
using YARG.Menu.Tour;
using YARG.Online;
using YARG.Online.Progress;
using YARG.Player;
using YARG.Scores;

namespace YARG.Menu.Updates
{
    /// <summary>
    /// Connects <see cref="ProgressSync"/> to this game: when it may work, and what has to be read again after it.
    /// </summary>
    public static class GameProgress
    {
        private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);
        /// <summary>Lets a menu appear first.</summary>
        private static readonly TimeSpan DelayAfterSong = TimeSpan.FromSeconds(2);

        private static EveryoneScores _everyone;
        private static CancellationTokenSource _cancel = new();
        private static DateTime _next;
        private static bool _isStarted;
        private static bool _isInMenus;
        /// <summary>Something came in that the game hasn't read yet.</summary>
        private static bool _hasNews;

        public static EveryoneScores Everyone => _everyone ??= new EveryoneScores(Path.Combine(ScoreContainer.ScoreDirectory, "everyone.json"));

        public static bool IsSyncing { get; private set; }
        /// <summary>The last time that everything was synced; null if that never happened.</summary>
        public static DateTime? SyncedAt { get; private set; }
        /// <summary>Why the last sync didn't work; null if it did.</summary>
        public static Exception Error { get; private set; }

        /// <summary>
        /// A tour that is open keeps what it has in memory, and would save it over what comes in.
        /// </summary>
        private static bool CanSync => _isInMenus && !LoadingScreen.IsActive && !GlobalVariables.OfflineMode &&
            ServerConnection.IsConnected && Error is not NewerProgressException &&
            MenuManager.Instance != null && MenuManager.Instance.GetComponentInChildren<TourMenu>() == null;

        /// <summary>Call this each time the library has been read, because the achievements of what comes in need the songs.</summary>
        public static void OnLibraryLoaded()
        {
            _next = default;
            if (_isStarted)
            {
                return;
            }

            _isStarted = true;
            SyncedAt = ScoreContainer.OpenProgress().State.SyncedAt;
            ServerConnection.Changed += () =>
            {
                Error = null;
                _next = default;
            };
            KeepSyncing().Forget();
        }

        /// <summary>Call this before a scene is loaded.</summary>
        public static void OnSceneChange(SceneIndex scene)
        {
            _isInMenus = scene == SceneIndex.Menu;
            if (_isInMenus)
            {
                _next = DateTime.UtcNow + DelayAfterSong;
            }
            else
            {
                Stop();
            }
        }

        /// <summary>Stops a sync before it changes anything more. It starts again when it can.</summary>
        public static void Stop() => _cancel.Cancel();

        /// <summary>Adds the progress of this copy to the account that is signed in now, after an <see cref="OtherOwnerException"/>.</summary>
        public static void AddToAccount()
        {
            ScoreContainer.OpenProgress().ForgetOwner();
            Error = null;
            _next = default;
        }

        private static async UniTaskVoid KeepSyncing()
        {
            while (true)
            {
                await UniTask.Delay(500, DelayType.Realtime);
                if (_hasNews && _isInMenus && !LoadingScreen.IsActive)
                {
                    ReadAgain();
                }

                if (DateTime.UtcNow >= _next && CanSync)
                {
                    _next = DateTime.UtcNow + Interval;
                    await Sync();
                }
            }
        }

        private static async UniTask Sync()
        {
            _cancel = new CancellationTokenSource();
            var ct = _cancel.Token;
            var sync = new ProgressSync(ScoreContainer.OpenProgress());
            IsSyncing = true;
            try
            {
                using var client = ServerConnection.CreateClient();
                string account = ServerConnection.Account.Name;
                await sync.Run(client, account, ct);
                SyncedAt = DateTime.UtcNow;
                if (!Everyone.IsCurrent(sync.ScoresVersion, account))
                {
                    await Everyone.Update(client, ct);
                    MusicLibraryMenu.NeedsReload();
                }

                Error = null;
            }
            catch (OperationCanceledException)
            {
                _next = default;
            }
            catch (Exception e)
            {
                Error = e;
                if (e is SyncException)
                {
                    YargLogger.LogFormatInfo("Progress wasn't synced: {0}", e.Message);
                }
                else
                {
                    YargLogger.LogException(e, "Failed to sync progress");
                }
            }
            finally
            {
                IsSyncing = false;
            }

            // Also what came in before it stopped
            if (sync.Received.Count > 0)
            {
                YargLogger.LogFormatInfo("Synced progress: {0} items came in", sync.Received.Count);
                _hasNews = true;
            }
        }

        private static void ReadAgain()
        {
            _hasNews = false;
            ScoreContainer.Reload();
            ChallengeTracker.CompleteSynced(PlayerContainer.Profiles.Select(profile => profile.Id));
            MusicLibraryMenu.NeedsReload();
            int unlocked = AchievementContainer.LoadSynced();
            if (unlocked > 0)
            {
                ToastManager.ToastInformation(unlocked == 1
                    ? UpdateText.Get("SyncInfo.Achievements.One")
                    : UpdateText.Get("SyncInfo.Achievements.Many", unlocked));
            }
        }
    }
}
