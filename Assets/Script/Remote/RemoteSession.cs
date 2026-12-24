using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Extensions;
using YARG.Core.Game;
using YARG.Core.Song;
using YARG.Gameplay;
using YARG.Menu.DifficultySelect;
using YARG.Menu.Persistent;
using YARG.Menu.ProfileList;
using YARG.Menu.ScoreScreen;
using YARG.Menu.Settings;
using YARG.Player;
using YARG.Playlists;
using YARG.Song;

namespace YARG.Remote
{
    /// <summary>
    /// Finds and starts songs, sets up players for them, and leaves them again, for the remote control.
    /// </summary>
    public static class RemoteSession
    {
        // The same limits as the difficulty select menu
        private const float MIN_SONG_SPEED = 0.1f;
        private const float MAX_SONG_SPEED = 50f;

        // The ones that can be picked in the menus
        private static readonly Instrument[] Instruments = EnumExtensions<Instrument>.Values
            .Where(instrument => instrument is not (Instrument.Band or Instrument.EliteDrums) &&
                instrument.ToNativeGameMode() != GameMode.ProGuitar)
            .ToArray();

        /// <summary>
        /// Lists the songs with <c>q</c> in their name or artist, at most <c>limit</c> of them. The difficulties
        /// include those the game would generate.
        /// </summary>
        public static object FindSongs(JObject args)
        {
            RefuseWithoutSongs();

            string query = (string) args["q"] ?? string.Empty;
            int limit = (int?) args["limit"] ?? 20;

            var found = SongContainer.Songs
                .Where(song => song.Name.Original.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    song.Artist.Original.Contains(query, StringComparison.OrdinalIgnoreCase))
                .ToList();

            return new
            {
                total = found.Count,
                songs = found.Take(limit).Select(song => new
                {
                    hash = song.Hash.ToString(),
                    name = song.Name.Original,
                    artist = song.Artist.Original,
                    source = song.Source.Original,
                    charter = song.Charter.Original,
                    length = song.SongLengthSeconds,
                    instruments = GetInstruments(song),
                }).ToList(),
            };
        }

        /// <summary>
        /// Replaces all connected players with <c>players</c>: a list of {instrument, difficulty, bot}, by default one
        /// person on Expert guitar. That person plays on the virtual gamepad.
        /// </summary>
        public static object SetPlayers(JObject args)
        {
            RefuseWhileLoading();
            if (GlobalVariables.Instance.CurrentScene == SceneIndex.Gameplay)
            {
                throw new RemoteRequestException(
                    "Players can't be changed during a song. Leave it first with POST /back.");
            }

            var requested = ((JArray) args["players"] ?? new JArray(new JObject()))
                .Cast<JObject>()
                .Select(player => (
                    Instrument: ParseOption(player["instrument"], Instrument.FiveFretGuitar, Instruments),
                    Difficulty: ParseOption(player["difficulty"], Difficulty.Expert, EnumExtensions<Difficulty>.Values),
                    IsBot: (bool?) player["bot"] ?? false))
                .ToList();

            if (requested.Count == 0)
            {
                throw new RemoteRequestException("At least one player is needed.");
            }

            if (requested.Count(player => !player.IsBot) > 1)
            {
                throw new RemoteRequestException(
                    "There is one virtual gamepad, so only one player can have \"bot\": false.");
            }

            if (requested.Any(player => !player.IsBot && PlayerSelectionRules.IsVocalsInstrument(player.Instrument)))
            {
                throw new RemoteRequestException(
                    "Vocals need a microphone, so only a bot can sing: set \"bot\": true.");
            }

            foreach (var player in PlayerContainer.Players.ToList())
            {
                PlayerContainer.DisposePlayer(player);
            }

            for (int i = 0; i < requested.Count; i++)
            {
                var (instrument, difficulty, isBot) = requested[i];
                var profile = GetProfile($"Remote {i + 1}");
                SetUpProfile(profile, instrument, difficulty, isBot);

                var player = PlayerContainer.CreatePlayerFromProfile(profile, false);
                if (!isBot)
                {
                    // Session controllers aren't saved with the profile
                    player.DeviceInfo.AddSessionController(RemoteInput.Device);
                }
            }

            return new { players = RemoteState.GetPlayers() };
        }

        /// <summary>
        /// Starts <c>song</c>, given by hash or exact name (with <c>artist</c> if several have that name), from any
        /// scene. Sets the <c>players</c> first if there are any in the request.
        /// </summary>
        public static object StartSong(JObject args)
        {
            RefuseWhileLoading();
            var song = FindSong(args);

            float speed = (float?) args["speed"] ?? 1f;
            if (speed is < MIN_SONG_SPEED or > MAX_SONG_SPEED)
            {
                throw new RemoteRequestException($"The speed must be from {MIN_SONG_SPEED} to {MAX_SONG_SPEED}.");
            }

            if (args["players"] != null)
            {
                SetPlayers(args);
            }

            var players = PlayerContainer.Players;
            if (players.Count == 0)
            {
                throw new RemoteRequestException("Nobody is playing. Add \"players\", or use POST /players first.");
            }

            foreach (var player in players)
            {
                RefuseUnplayable(song, player.Profile);
            }

            foreach (var player in players)
            {
                player.SittingOut = false;
                player.Profile.RestoreSavedModifiers();
                PlayerSelectionRules.CollectPossibleModifiers(player.Profile, new List<Modifier>());
            }

            var singer = players.FirstOrDefault(player =>
                PlayerSelectionRules.IsVocalsInstrument(player.Profile.CurrentInstrument));
            if (singer != null)
            {
                PlayerSelectionRules.ShareVocalModifiers(singer, players);
            }

            LeaveMenus();
            Setlist.EndShow();
            GlobalVariables.State = PersistentState.Default;
            GlobalVariables.State.SongSpeed = speed;
            GlobalVariables.State.SetPlaybackSong(song);
            GlobalVariables.Instance.LoadScene(SceneIndex.Gameplay);

            return new
            {
                hash = song.Hash.ToString(),
                name = song.Name.Original,
                artist = song.Artist.Original,
                speed,
                players = RemoteState.GetPlayers(),
            };
        }

        /// <summary>
        /// Pauses or resumes the song. Resuming takes a moment, because the game rewinds a little first.
        /// </summary>
        public static object SetPaused(bool paused)
        {
            var gameManager = GetGameManager();
            if (paused && gameManager.Paused && gameManager.Rewinding)
            {
                throw new RemoteRequestException("The song is just being resumed. Try again when it is playing.");
            }

            if (gameManager.Paused != paused)
            {
                gameManager.TogglePause();
                if (gameManager.Paused != paused && !gameManager.Rewinding)
                {
                    throw new RemoteRequestException(
                        "The game doesn't allow that now: a dialog is open, the song was failed, or no practice " +
                        "section is selected.");
                }
            }

            return new { paused = gameManager.Paused, rewinding = gameManager.Rewinding };
        }

        public static object Restart()
        {
            GetGameManager();
            GlobalVariables.Instance.LoadScene(SceneIndex.Gameplay);
            return new { restarting = true };
        }

        /// <summary>
        /// Leaves the song, the score screen or any other scene for the main menu.
        /// </summary>
        public static object BackToMenu()
        {
            RefuseWhileLoading();
            switch (GlobalVariables.Instance.CurrentScene)
            {
                case SceneIndex.Menu:
                    throw new RemoteRequestException(
                        "The game is already in the menus. To go back one menu, use POST /menu with action Red.");
                case SceneIndex.Gameplay:
                    GetGameManager().ForceQuitSong();
                    break;
                default:
                    GlobalVariables.Instance.LoadScene(SceneIndex.Menu);
                    break;
            }

            return new { leaving = true };
        }

        public static object QuitGame()
        {
            QuitAfterReply().Forget();
            return new { quitting = true };
        }

        private static async UniTaskVoid QuitAfterReply()
        {
            // The reply is sent from another thread, and quitting closes the server
            await UniTask.Delay(500, DelayType.Realtime);
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            UnityEngine.Application.Quit();
#endif
        }

        private static void RefuseWhileLoading()
        {
            if (RemoteState.IsLoading())
            {
                throw new RemoteRequestException("The game is loading. Wait until GET /state says it isn't.");
            }
        }

        private static void RefuseWithoutSongs()
        {
            if (SongContainer.Count == 0)
            {
                throw new RemoteRequestException("The song library is still loading, or it is empty.");
            }
        }

        private static void RefuseUnplayable(SongEntry song, YargProfile profile)
        {
            var instrument = profile.CurrentInstrument;
            var vocalChart = VocalChartSelector.ForPreference(profile.PartyVocalsChartPreference);

            bool hasInstrument = profile.GameMode.PossibleInstrumentsForSong(song).Contains(instrument) &&
                PlayerSelectionRules.SongHasInstrument(song, instrument) &&
                (!PlayerSelectionRules.IsVocalsInstrument(instrument) ||
                    PlayerSelectionRules.CanPlayVocalChart(new[] { song }, vocalChart));

            if (!hasInstrument || !GetDifficulties(song, instrument).Contains(profile.CurrentDifficulty.ToString()))
            {
                var available = GetInstruments(song).Select(pair => $"{pair.Key} ({string.Join(", ", pair.Value)})");
                throw new RemoteRequestException($"{song.Name.Original} has no {profile.CurrentDifficulty} " +
                    $"{instrument} for {profile.Name}. It has: {string.Join("; ", available)}");
            }
        }

        private static SongEntry FindSong(JObject args)
        {
            RefuseWithoutSongs();

            string wanted = (string) args["song"];
            if (string.IsNullOrEmpty(wanted))
            {
                throw new RemoteRequestException("\"song\" is missing: the hash or exact name from GET /songs.");
            }

            if (wanted.Length == HashWrapper.HASH_SIZE_IN_BYTES * 2 && wanted.All(Uri.IsHexDigit))
            {
                return SongContainer.SongsByHash.TryGetValue(HashWrapper.FromString(wanted), out var songs)
                    ? songs[0]
                    : throw new RemoteRequestException($"No song has the hash {wanted}. Search with GET /songs?q=...");
            }

            string artist = (string) args["artist"];
            var matches = SongContainer.Songs
                .Where(song => song.Name.Original.Equals(wanted, StringComparison.OrdinalIgnoreCase) &&
                    (artist == null || song.Artist.Original.Equals(artist, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            if (matches.Count == 0)
            {
                throw new RemoteRequestException($"No song is called exactly \"{wanted}\"" +
                    (artist == null ? "" : $" by \"{artist}\"") + ". Search with GET /songs?q=...");
            }

            if (matches.Count > 1)
            {
                var options = matches.Select(song =>
                    $"{song.Hash} ({song.Artist.Original}, {song.Source.Original}, {song.Charter.Original})");
                throw new RemoteRequestException(
                    $"Several songs are called \"{wanted}\". Use a hash: {string.Join("; ", options)}");
            }

            return matches[0];
        }

        private static Dictionary<string, List<string>> GetInstruments(SongEntry song) => Instruments
            .Where(instrument => PlayerSelectionRules.SongHasInstrument(song, instrument))
            .ToDictionary(instrument => instrument.ToString(), instrument => GetDifficulties(song, instrument));

        private static List<string> GetDifficulties(SongEntry song, Instrument instrument)
        {
            // This also changes the profile's difficulty, so don't give it a real one
            var difficulties = new List<Difficulty>();
            PlayerSelectionRules.CollectPossibleDifficulties(new YargProfile { CurrentInstrument = instrument },
                new[] { song }, difficulties);
            return difficulties.ConvertAll(difficulty => difficulty.ToString());
        }

        private static YargProfile GetProfile(string name)
        {
            var profile = PlayerContainer.Profiles.FirstOrDefault(existing => existing.Name == name);
            if (profile == null)
            {
                profile = new YargProfile { Name = name };
                PlayerContainer.AddProfile(profile);
            }

            return profile;
        }

        private static void SetUpProfile(YargProfile profile, Instrument instrument, Difficulty difficulty, bool isBot)
        {
            profile.IsBot = isBot;
            profile.CurrentDifficulty = profile.DifficultyFallback = difficulty;

            if (PlayerSelectionRules.IsVocalsInstrument(instrument))
            {
                // Singers all get the same mode and instrument, and the preference picks the chart
                ProfileSettingsCatalog.ApplyGameModeDefaults(profile, GameMode.Vocals);
                profile.PartyVocalsChartPreference = instrument == Instrument.Vocals
                    ? PartyVocalsChartPreference.Solo
                    : PartyVocalsChartPreference.Harmony;
            }
            else
            {
                ProfileSettingsCatalog.ApplyGameModeDefaults(profile, instrument.ToNativeGameMode());
                profile.CurrentInstrument = profile.PreferredInstrument = instrument;
            }
        }

        /// <summary>
        /// Closes what would otherwise get in the way of the next song.
        /// </summary>
        private static void LeaveMenus()
        {
            DialogManager.Instance.ClearDialog();

            if (GlobalVariables.Instance.CurrentScene == SceneIndex.Menu)
            {
                // It isn't part of the menu scene, so it would stay open
                SettingsMenu.Instance.gameObject.SetActive(false);
            }

            // The score screen clears the state when it closes, so that has to happen before the next song is set
            var scoreScreen = UnityEngine.Object.FindAnyObjectByType<ScoreScreenMenu>();
            if (scoreScreen != null)
            {
                scoreScreen.gameObject.SetActive(false);
            }
        }

        private static GameManager GetGameManager()
        {
            RefuseWhileLoading();
            var gameManager = UnityEngine.Object.FindAnyObjectByType<GameManager>();
            if (gameManager == null || !gameManager.IsSongStarted)
            {
                throw new RemoteRequestException("No song is being played. Start one with POST /song.");
            }

            return gameManager;
        }

        private static T ParseOption<T>(JToken value, T fallback, T[] options)
        {
            if (value == null)
            {
                return fallback;
            }

            foreach (var option in options)
            {
                if (option.ToString().Equals(value.ToString(), StringComparison.OrdinalIgnoreCase))
                {
                    return option;
                }
            }

            throw new RemoteRequestException($"\"{value}\" is not one of: {string.Join(", ", options)}");
        }
    }
}
