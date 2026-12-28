using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using RockHero.Sync;
using UnityEngine;
using YARG.Career;
using YARG.Core.Logging;
using YARG.Core.Song;
using YARG.Helpers;
using YARG.Localization;
using YARG.Menu.Data;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Persistent;
using YARG.Menu.Updates;
using YARG.Online;
using YARG.Playlists;
using YARG.Settings;

namespace YARG.Song
{
    /// <summary>
    /// Gets the full versions of light songs from the server in time: the chosen song, and the ones that will probably come
    /// after it. Without the server, only the songs that are on this device are shown. See docs/song-streaming.md.
    /// </summary>
    public static class SongDownloads
    {
        private const string TEXT = "Menu.SongDownloads.";
        private const int MAX_AHEAD = 10;
        private const float GIVE_UP_SECONDS = 20f;
        private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(5);

        private static ServerClient _client;
        private static HashSet<string> _here;
        private static bool _isChecking;
        private static bool _hasToTell;
        /// <summary>The last check failed because the server refuses this computer.</summary>
        private static SyncException _refusal;

        /// <summary>Null until the game has started.</summary>
        public static SongStore Store { get; private set; }

        private static bool HasServer => _here == null;

        public static void Initialize()
        {
            Store = new SongStore(Path.Combine(PathHelper.PersistentDataPath, "fullsongs"), GetClient,
                () => (long) SettingsManager.Settings.SongCacheSize.Value << 30);
            FullSong.Source = Store;
            ServerConnection.Changed += () => _client = null;
            Setlist.Changed += () =>
            {
                // While it is played, the song that was chosen is the first one
                if (!Setlist.IsPlaying)
                {
                    WantIfAny(Setlist.ResolveSongs());
                }
            };
        }

        private static ISongClient GetClient() => _client ??= ServerConnection.CreateClient();

        #region Downloading

        /// <summary>Call this when a song was chosen to be played.</summary>
        public static void OnSongChosen(in PersistentState state)
        {
            var songs = new List<SongEntry> { state.CurrentSong };
            if (state.CurrentChallenge is { } challenge)
            {
                songs.AddRange(challenge.Challenge.Songs.Skip(challenge.SongIndex + 1).Select(song => song.Entry));
            }

            if (Setlist.IsPlaying)
            {
                songs.AddRange(Setlist.ResolveRemainingSongs());
            }

            if (state.CurrentCareer is { } career)
            {
                songs.AddRange(GetNextCareerSongs(career));
            }

            Want(songs);
        }

        /// <summary>The rest of the tier, and the next one.</summary>
        private static IEnumerable<SongEntry> GetNextCareerSongs(CareerContext context)
        {
            if (!Settings.Customization.CustomContentManager.Careers.TryGetPresetById(context.CareerId, out var career))
            {
                return Enumerable.Empty<SongEntry>();
            }

            return career.Tiers.Skip(context.TierIndex).Take(2)
                .SelectMany((tier, index) => tier.Songs.Skip(index == 0 ? context.SongIndex + 1 : 0))
                .Select(song => song.SongEntry);
        }

        /// <summary>Downloads these songs in this order, as far as they are light and not here yet.</summary>
        public static void Want(IEnumerable<SongEntry> songs) => Store?.Want(songs
            .Where(song => song?.FullSong != null)
            .Select(song => song.FullSong.Value)
            .Distinct()
            .Take(1 + MAX_AHEAD));

        /// <summary>Like <see cref="Want"/>, but an empty list changes nothing.</summary>
        private static void WantIfAny(IReadOnlyCollection<SongEntry> songs)
        {
            if (songs.Count > 0)
            {
                Want(songs);
            }
        }

        /// <summary>Whether a song can be played right away.</summary>
        public static bool IsHere(SongEntry song) => song.FullSong is not { } full || Store == null || Store.Has(full);

        /// <summary>
        /// Waits until a song can be played, with its progress on the loading screen. Tells the player when it doesn't work.
        /// </summary>
        /// <param name="context">Null for a loading screen of its own, if there is something to wait for.</param>
        public static async UniTask<bool> Prepare(SongEntry song, LoadingContext context = null)
        {
            if (IsHere(song))
            {
                return true;
            }

            using var ownContext = context == null ? new LoadingContext() : null;
            context ??= ownContext;
            context.SetLoadingText(Localize.Key(TEXT + "Downloading"));

            // It was chosen before, but that can have failed, or something else can have been wanted since
            var full = song.FullSong.Value;
            if (!Store.IsFirst(full))
            {
                Want(new[] { song });
            }

            long received = -1;
            float lastTime = Time.realtimeSinceStartup;
            while (!Store.Has(full))
            {
                long now = Store.GetReceived(full);
                if (now != received)
                {
                    received = now;
                    lastTime = Time.realtimeSinceStartup;
                    context.SetSubText(Localize.KeyFormat(TEXT + "Progress", UpdateText.GetSize(now), UpdateText.GetSize(full.Size)));
                }

                var error = Store.GetError(full);
                if (error is SyncException { IsDeviceRefused: true } refusal)
                {
                    if (!await DeviceApprovalPage.Show(refusal, ServerConnection.Account.Server))
                    {
                        return false;
                    }

                    Want(new[] { song });
                    lastTime = Time.realtimeSinceStartup;
                    continue;
                }

                if (error != null || Time.realtimeSinceStartup - lastTime > GIVE_UP_SECONDS)
                {
                    string reason = error?.Message ?? Localize.Key(TEXT + "NoAnswer");
                    ToastManager.ToastError(Localize.KeyFormat(TEXT + "Failed", reason));
                    return false;
                }

                await UniTask.NextFrame();
            }

            return true;
        }

        #endregion

        #region Without the server

        /// <summary>Whether to leave a song out of the library, because it can't be played now.</summary>
        public static bool IsHidden(SongEntry song) =>
            !HasServer && song.FullSong is { } full && !_here.Contains(full.Sha256);

        /// <summary>Whether the server can be reached with the account of this copy. Takes 5 seconds at most.</summary>
        public static async Task<bool> CheckServer()
        {
            _refusal = null;
            if (GlobalVariables.OfflineMode || !ServerConnection.IsConnected)
            {
                return false;
            }

            using var timeout = new CancellationTokenSource(CheckTimeout);
            using var client = ServerConnection.CreateClient();
            try
            {
                await client.GetAccount(timeout.Token);
                return true;
            }
            catch (Exception e) when (e is SyncException or OperationCanceledException)
            {
                YargLogger.LogFormatWarning("The server can't be used: {0}", e.Message);
                _refusal = e is SyncException { IsDeviceRefused: true } refusal ? refusal : null;
                return false;
            }
        }

        /// <summary>Call this when the library was read at the start of the game.</summary>
        public static async UniTask OnLibraryLoaded(Task<bool> serverCheck)
        {
            if (!SongContainer.Songs.Any(song => song.FullSong != null) || await serverCheck)
            {
                return;
            }

            _here = SongContainer.Songs.Where(song => song.FullSong != null && IsHere(song))
                .Select(song => song.FullSong.Value.Sha256).ToHashSet();
            RefreshLibrary();
            _hasToTell = true;
        }

        /// <summary>Call this when the dialogs of the main menu are done. There can only be one at a time.</summary>
        public static void OnStartupDialogsClosed()
        {
            if (_hasToTell)
            {
                _hasToTell = false;
                ShowOffline();
            }
        }

        /// <summary>Call this when the main menu appears. Shows the whole library again once the server is back.</summary>
        public static void OnMainMenu()
        {
            if (!HasServer && !_isChecking && !LoadingScreen.IsActive)
            {
                TryAgain(false).Forget();
            }
        }

        private static async UniTask TryAgain(bool isAsked)
        {
            _isChecking = true;
            try
            {
                using var context = isAsked ? new LoadingContext() : null;
                context?.SetLoadingText(Localize.Key(TEXT + "Checking"));
                if (await CheckServer())
                {
                    _here = null;
                    RefreshLibrary();
                    return;
                }
            }
            finally
            {
                _isChecking = false;
            }

            if (!isAsked)
            {
                return;
            }

            if (_refusal == null)
            {
                ShowOffline();
            }
            else if (await DeviceApprovalPage.Show(_refusal, ServerConnection.Account.Server))
            {
                await TryAgain(true);
            }
        }

        private static void RefreshLibrary()
        {
            SongContainer.RequestContainerRefresh();
            MusicLibraryMenu.SetReload(MusicLibraryReloadState.Full);
        }

        private static void ShowOffline()
        {
            string reason = Localize.Key(TEXT + (!ServerConnection.IsConnected ? "SignedOut"
                : _refusal != null ? "NotApproved" : "Unreachable"));
            var dialog = DialogManager.Instance.ShowMessage(Localize.Key(TEXT + "Offline"),
                reason + "\n\n" + Localize.KeyFormat(TEXT + "OnlyHere", SongContainer.Count));
            dialog.ClearButtons();
            dialog.AddDialogButton("Menu.Common.Continue", MenuData.Colors.BrightButton, DialogManager.Instance.ClearDialog);
            dialog.AddDialogButton(TEXT + (_refusal != null ? "Approve" : "TryAgain"), MenuData.Colors.ConfirmButton, () =>
            {
                DialogManager.Instance.ClearDialog();
                TryAgain(true).Forget();
            });
        }

        #endregion
    }
}
