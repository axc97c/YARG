using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using RockHero.Sync;
using UnityEngine;
using YARG.Core.Logging;
using YARG.Core.Song;
using YARG.Core.Utility;
using YARG.Online;
using YARG.Song;

namespace YARG.Menu.MusicLibrary
{
    /// <summary>
    /// Selects the songs that someone picks on the website with their phone, where searching is easier than with a guitar.
    /// The server has no list of its own of what is in this library, so it gets that from here. See docs/phone-picks.md.
    /// </summary>
    public static class PhonePicks
    {
        private static readonly TimeSpan DelayWhenSignedOut = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan DelayAfterError = TimeSpan.FromMinutes(1);

        /// <summary>
        /// Tells the server which of the open games this is. It lets guests in, so nobody may be able to guess it. In as few
        /// characters as possible, because <see cref="QrCode"/> only has room for 62 with the address.
        /// </summary>
        private static readonly string Game = CreateId();

        private static bool _isStarted;

        /// <summary>The page to pick songs on for this game, without an account. Null while the server isn't connected.</summary>
        public static string Link { get; private set; }

        /// <summary>Call this each time the library has been read.</summary>
        public static void OnLibraryLoaded()
        {
            if (!_isStarted)
            {
                _isStarted = true;
                KeepWaiting().Forget();
            }
        }

        private static async UniTaskVoid KeepWaiting()
        {
            var ct = Application.exitCancellationToken;
            Account account = null;
            ServerClient client = null;
            int? sentRevision = null;
            string lastError = null;

            while (!ct.IsCancellationRequested)
            {
                var current = GlobalVariables.OfflineMode ? null : ServerConnection.Account;
                if (current == null)
                {
                    Link = null;
                    await UniTask.Delay(DelayWhenSignedOut, DelayType.Realtime);
                    continue;
                }

                try
                {
                    if (current != account)
                    {
                        client?.Dispose();
                        client = ServerConnection.CreateClient();
                        (account, sentRevision) = (current, null);
                    }

                    int revision = SongContainer.LibraryRevision;
                    if (sentRevision != revision)
                    {
                        var songs = GetSongs();
                        await Task.Run(() => client.SendSongs(Game, songs, ct), ct);
                        sentRevision = revision;
                    }

                    Link = $"{account.Server.TrimEnd('/')}/songs/{Game}";

                    var pick = await Task.Run(() => client.WaitForPick(Game, ct), ct);
                    if (pick.SongsNeeded)
                    {
                        sentRevision = null;
                    }
                    else if (pick.Song != null &&
                        SongContainer.SongsByHash.TryGetValue(HashWrapper.FromString(pick.Song), out var found))
                    {
                        MusicLibraryMenu.PickSong(found.Find(song => !song.IsDuplicate) ?? found[0]);
                    }

                    lastError = null;
                }
                catch (OperationCanceledException)
                {
                    // The game closes
                }
                catch (Exception e)
                {
                    Link = null;
                    if (e.Message != lastError)
                    {
                        lastError = e.Message;
                        YargLogger.LogFormatInfo("Songs can't be picked on a phone now: {0}", e.Message);
                    }

                    await UniTask.Delay(DelayAfterError, DelayType.Realtime);
                }
            }

            client?.Dispose();
        }

        private static string CreateId()
        {
            var bytes = new byte[16];
            using var random = RandomNumberGenerator.Create();
            random.GetBytes(bytes);
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        private static List<PhoneSong> GetSongs() => SongContainer.Songs
            .Where(song => !song.IsDuplicate)
            .Select(song => new PhoneSong
            {
                Id = song.Hash.ToString(),
                Name = RichTextUtils.StripRichTextTags(song.Name),
                Artist = RichTextUtils.StripRichTextTags(song.Artist),
                Source = GetSource(song),
            })
            .ToList();

        /// <summary>The game and charter, as far as they are known, because many songs are in the library more than once.</summary>
        private static string GetSource(SongEntry song)
        {
            string game = SongSources.TryGetSource(song.Source, out var source) ? source.GetDisplayName() : "";
            string charter = RichTextUtils.StripRichTextTags(song.Charter);
            return string.Join(", ", new[] { game, charter }.Where(part => !string.IsNullOrWhiteSpace(part)));
        }
    }
}
