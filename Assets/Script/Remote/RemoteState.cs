using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using YARG.Core.Utility;
using YARG.Gameplay;
using YARG.Gameplay.HUD;
using YARG.Helpers;
using YARG.Menu;
using YARG.Menu.ListMenu;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Menu.Scores;
using YARG.Menu.Settings;
using YARG.Player;

namespace YARG.Remote
{
    /// <summary>
    /// Describes what the game is doing and showing, for the remote control.
    /// </summary>
    public static class RemoteState
    {
        private const int MAX_ERRORS = 20;

        // Also used as the lock, since errors can be logged from any thread
        private static readonly Queue<object> RecentErrors = new();

        private static double _frameRate;

        public static void Initialize()
        {
            // YargLogger passes its messages on to Unity's log, so this gets those as well
            Application.logMessageReceivedThreaded += OnLogMessageReceived;
            MeasureFrameRate().Forget();
        }

        private static void OnLogMessageReceived(string message, string stackTrace, LogType type)
        {
            if (type is LogType.Log or LogType.Warning)
            {
                return;
            }

            // YargLogger adds a link to the source file for the editor's console
            message = Regex.Replace(message, "<a href=[^>]*>|</a>", "");
            if (type == LogType.Exception)
            {
                message = $"{message}\n{stackTrace}".TrimEnd();
            }

            lock (RecentErrors)
            {
                RecentErrors.Enqueue(new { time = DateTime.Now.ToString("HH:mm:ss.fff"), message });
                if (RecentErrors.Count > MAX_ERRORS)
                {
                    RecentErrors.Dequeue();
                }
            }
        }

        private static async UniTaskVoid MeasureFrameRate()
        {
            while (true)
            {
                int startFrame = Time.frameCount;
                double startTime = Time.realtimeSinceStartupAsDouble;
                await UniTask.Delay(1000, ignoreTimeScale: true);
                _frameRate = (Time.frameCount - startFrame) / (Time.realtimeSinceStartupAsDouble - startTime);
            }
        }

        /// <summary>
        /// Works in every scene, also while scenes are loading. Whatever doesn't exist at the time is null.
        /// </summary>
        public static object GetState()
        {
            var library = UnityEngine.Object.FindFirstObjectByType<MusicLibraryMenu>();

            object[] errors;
            lock (RecentErrors)
            {
                errors = RecentErrors.ToArray();
            }

            return new
            {
                scene = GlobalVariables.Instance != null ? GlobalVariables.Instance.CurrentScene.ToString() : null,
                loading = IsLoading(),
                menu = GetMenu(),
                settingsOpen = SettingsMenu.Instance != null && SettingsMenu.Instance.gameObject.activeSelf,
                selected = GetSelectedText(),
                selectedRow = GetSelectedRowText(),
                searchText = library != null ? library.SearchText : null,
                textFieldFocused = FocusedTextField != null,
                dialog = GetDialog(),
                players = GetPlayers(),
                frameRate = Math.Round(_frameRate, 1),
                focused = Application.isFocused,
                song = GetSong(),
                results = GetResults(),
                achievements = RemoteAchievements.GetState(),
                tour = RemoteTour.GetState(),
                everyone = UnityEngine.Object.FindFirstObjectByType<EveryonePanel>()?.Text,
                updates = RemoteUpdates.GetState(),
                errors,
            };
        }

        /// <summary>
        /// The connected players, also while no song is played.
        /// </summary>
        public static object GetPlayers()
        {
            return PlayerContainer.Players.Select(player => new
            {
                name = player.Profile.Name,
                instrument = player.Profile.CurrentInstrument.ToString(),
                difficulty = player.Profile.CurrentDifficulty.ToString(),
                bot = player.Profile.IsBot,
                sittingOut = player.SittingOut,
            }).ToArray();
        }

        public static bool IsLoading()
        {
            // Menu inputs are disabled from the moment a scene change starts until the new scene is there
            return (LoadingScreen.Instance != null && LoadingScreen.IsActive) ||
                (Navigator.Instance != null && Navigator.Instance.DisableMenuInputs);
        }

        private static string GetMenu()
        {
            if (MenuManager.Instance != null)
            {
                return MenuManager.Instance.CurrentMenu.ToString();
            }

            // Not found while the pause menu is closed, as its object is inactive then
            var pauseMenu = UnityEngine.Object.FindFirstObjectByType<PauseMenuManager>();
            return pauseMenu != null && pauseMenu.IsOpen ? pauseMenu.CurrentMenu.ToString() : null;
        }

        private static string GetSelectedText()
        {
            var group = NavigationGroup.CurrentNavigationGroup;
            var item = group != null ? group.SelectedBehaviour : null;
            return item != null ? JoinTexts(item.GetComponentsInChildren<TMP_Text>().Select(i => i.text), " | ") : null;
        }

        /// <summary>
        /// The selected row of a song list, or of another long list, as those have no navigation group.
        /// </summary>
        private static string GetSelectedRowText()
        {
            var menus = MenuManager.Instance;
            var row = menus != null ? menus.GetComponentInChildren<IListMenuLayoutRefresh>()?.SelectedRow : null;
            return row != null ? JoinTexts(new[] { row.GetPrimaryText(true), row.GetSecondaryText(true) }, " - ") : null;
        }

        /// <summary>
        /// The text field being typed in, or null.
        /// </summary>
        public static TMP_InputField FocusedTextField
        {
            get
            {
                var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
                var field = selected != null ? selected.GetComponentInParent<TMP_InputField>() : null;
                return field != null && field.isFocused ? field : null;
            }
        }

        private static object GetDialog()
        {
            var dialog = DialogManager.Instance != null ? DialogManager.Instance.CurrentDialog : null;
            if (dialog == null)
            {
                return null;
            }

            var buttonTexts = dialog.GetComponentsInChildren<ColoredButton>().Select(i => i.Text).ToArray();

            // Each kind of dialog has its own text fields, so take everything that isn't the title or a button
            var messageTexts = dialog.GetComponentsInChildren<TMP_Text>()
                .Where(i => i != dialog.Title && !buttonTexts.Contains(i));

            return new
            {
                title = dialog.Title != null ? dialog.Title.text : null,
                message = JoinTexts(messageTexts.Select(i => i.text), "\n"),
                buttons = buttonTexts.Where(i => i != null).Select(i => i.text).ToArray(),
            };
        }

        private static object GetSong()
        {
            var manager = UnityEngine.Object.FindFirstObjectByType<GameManager>();
            if (manager == null || manager.Song == null)
            {
                return null;
            }

            string name = manager.Song.Name.ToString();
            string artist = manager.Song.Artist.ToString();
            string hash = manager.Song.Hash.ToString();

            // The rest doesn't exist until everything is loaded
            if (!manager.IsSongStarted)
            {
                return new { name, artist, hash, started = false };
            }

            return new
            {
                name,
                artist,
                hash,
                venue = Path.GetFileNameWithoutExtension(manager.BackgroundManager.VenueFile),
                camera = manager.VenueCameraManager?.CurrentCamera?.name,
                position = manager.SongTime,
                length = manager.SongLength,
                started = manager.Started,
                paused = manager.Paused,
                rewinding = manager.Rewinding,
                failed = manager.PlayerHasFailed,
                speed = manager.SongSpeed,
                bandScore = manager.BandScore,
                bandCombo = manager.BandCombo,
                stars = manager.BandStars,
                players = manager.Players.Select(player => new
                {
                    name = player.Player.Profile.Name,
                    character = Path.GetFileNameWithoutExtension(
                        ProfileCustomization.GetUsedCharacter(player.Player.Profile)?.Identifier),
                    score = player.Score,
                    combo = player.Combo,
                    notesHit = player.NotesHit,
                    notesMissed = player.MissedSoFar,
                    totalNotes = player.TotalNotes,
                    starPower = player.BaseEngine.GetStarPowerBarAmount(),
                }).ToArray(),
            };
        }

        /// <summary>
        /// The final scores, or null outside the score screen.
        /// </summary>
        private static object GetResults()
        {
            if (GlobalVariables.Instance == null || GlobalVariables.Instance.CurrentScene != SceneIndex.Score ||
                GlobalVariables.State.ScoreScreenStats is not { } stats)
            {
                return null;
            }

            return new
            {
                song = GlobalVariables.State.CurrentSong?.Name.ToString(),
                bandScore = stats.BandScore,
                stars = stats.BandStars,
                players = stats.PlayerScores.Select(card => new
                {
                    name = card.Player.Profile.Name,
                    score = card.Stats.TotalScore,
                    maxCombo = card.Stats.MaxCombo,
                    notesHit = card.Stats.NotesHit,
                    notesMissed = card.Stats.NotesMissed,
                    totalNotes = card.Stats.TotalNotes,
                }).ToArray(),
            };
        }

        private static string JoinTexts(IEnumerable<string> texts, string separator)
        {
            return string.Join(separator, texts
                .Where(i => !string.IsNullOrWhiteSpace(i))
                .Select(i => RichTextUtils.StripRichTextTags(i).Trim()));
        }

        /// <summary>
        /// Saves what the game shows as a PNG in the remote-control folder of the persistent data, replacing an earlier
        /// one of the same name. Takes an optional <c>name</c>.
        /// </summary>
        public static async UniTask<object> TakeScreenshot(JObject args)
        {
            string name = (string) args["name"] ?? "screenshot";
            if (!Regex.IsMatch(name, @"\A[A-Za-z0-9_-]+\z"))
            {
                throw new RemoteRequestException("The name can only have letters, digits, - and _ in it.");
            }

            await UniTask.WaitForEndOfFrame(GlobalVariables.Instance);

            // Read from the screen's own buffer, so other windows on top don't matter. It already holds sRGB values, which
            // are copied as they are. RGB24 leaves out its alpha, which would make parts of the PNG see-through.
            var texture = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
            RenderTexture.active = null;
            texture.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
            byte[] png = texture.EncodeToPNG();
            var result = new { path = GetScreenshotPath(name), texture.width, texture.height };
            UnityEngine.Object.Destroy(texture);

            File.WriteAllBytes(result.path, png);
            return result;
        }

        private static string GetScreenshotPath(string name)
        {
            string folder = Path.Combine(PathHelper.PersistentDataPath, "remote-control");
            Directory.CreateDirectory(folder);
            return Path.Combine(folder, name + ".png");
        }
    }
}
