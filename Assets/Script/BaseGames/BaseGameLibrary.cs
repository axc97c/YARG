using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using YARG.Career;
using YARG.Core.Logging;
using YARG.Core.Song;
using YARG.Helpers;
using YARG.Settings;
using YARG.Song;

namespace YARG.BaseGames
{
    /// <summary>
    /// The base game picked on the main menu ("Everything" when none), which scopes the music library
    /// and career list to that game's folder (plus its DLC folder when enabled). Also builds one career
    /// per game from a <c>career.json</c> setlist kept in the game's folder.
    /// </summary>
    /// <remarks>
    /// Games are the subfolders of <c>Root</c> in <c>basegames.json</c>, which defaults to the first
    /// song folder's "1 Official" subfolder. Artwork (<c>background.jpg/png</c>) lives in each game
    /// folder, or in the root for "Everything", so copyrighted images never enter this repository.
    /// </remarks>
    public static class BaseGameLibrary
    {
        private const string DEFAULT_ROOT_FOLDER = "1 Official";
        private const string CAREER_FILE = "career.json";
        private static readonly string[] BackgroundFiles = { "background.jpg", "background.jpeg", "background.png" };

        private class State
        {
            public string Root;
            public string Selected;
            public bool IncludeDlc = true;
            public List<GroupState> Groups;
        }

        private class GroupState
        {
            public string Name;
            public List<string> Games;
        }

        private class CareerFile
        {
            public string CareerName;
            public List<TierFile> Tiers;
        }

        private class TierFile
        {
            public string Name;
            public string Kind;
            public List<SongFile> Songs;
        }

        private class SongFile
        {
            public string File;
        }

        private static State _state;
        private static List<BaseGame> _games;
        private static readonly Dictionary<Guid, BaseGame> _careerGames = new();

        private static string StateFile => Path.Combine(PathHelper.PersistentDataPath, "basegames.json");

        /// <summary>Raised after the selected game or DLC option changes.</summary>
        public static event Action Changed;

        public static IReadOnlyList<BaseGame> Games
        {
            get
            {
                Load();
                return _games;
            }
        }

        /// <summary>The selected game, or null for "Everything".</summary>
        public static BaseGame Selected
        {
            get
            {
                Load();
                return _games.FirstOrDefault(game =>
                    string.Equals(game.Name, _state.Selected, StringComparison.OrdinalIgnoreCase));
            }
        }

        public static bool IncludeDlc
        {
            get
            {
                Load();
                return _state.IncludeDlc;
            }
            set
            {
                Load();
                _state.IncludeDlc = value;
                Save();
            }
        }

        /// <summary>Songs outside the selected game are hidden by this; null when "Everything" is selected.</summary>
        public static Func<SongEntry, bool> ScopePredicate
        {
            get
            {
                var game = Selected;
                if (game == null)
                    return null;

                bool includeDlc = _state.IncludeDlc;
                return song => BaseGameCatalog.IsInScope(song.ActualLocation, game, includeDlc);
            }
        }

        public static string GetDisplayName(BaseGame game) => BaseGameCatalog.GetDisplayName(game.Name);

        /// <summary>
        /// The groups of games listed in <c>basegames.json</c>, in file order, with games that exist on
        /// disk only. Games not in any group are shown on their own beside the groups.
        /// </summary>
        public static IReadOnlyList<(string Name, List<BaseGame> Games)> Groups
        {
            get
            {
                Load();
                return (_state.Groups ?? new List<GroupState>())
                    .Select(group => (group.Name, (group.Games ?? new List<string>())
                        .Select(name => _games.FirstOrDefault(game =>
                            string.Equals(game.Name, name, StringComparison.OrdinalIgnoreCase)))
                        .Where(game => game != null)
                        .ToList()))
                    .Where(group => group.Item2.Count > 0)
                    .ToList();
            }
        }

        public static void Select(BaseGame game)
        {
            Load();
            _state.Selected = game?.Name;
            Save();
        }

        /// <summary>The background image for a game (or for "Everything" when null), if one exists.</summary>
        public static string GetBackground(BaseGame game)
        {
            Load();
            var folder = game?.Folder ?? _state.Root;
            if (string.IsNullOrEmpty(folder))
                return null;

            return BackgroundFiles.Select(name => Path.Combine(folder, name)).FirstOrDefault(File.Exists);
        }

        /// <summary>
        /// The game's back-of-the-box song highlights from <c>highlights.txt</c> in its folder, one
        /// "Artist|Title" per line, or an empty list when there is no such file.
        /// </summary>
        public static List<(string Artist, string Title)> GetHighlights(BaseGame game)
        {
            var path = Path.Combine(game.Folder, "highlights.txt");
            if (!File.Exists(path))
                return new List<(string, string)>();

            return File.ReadAllLines(path)
                .Select(line => line.Split('|'))
                .Where(parts => parts.Length == 2)
                .Select(parts => (parts[0].Trim(), parts[1].Trim()))
                .ToList();
        }

        /// <summary>Whether a career is shown while the current game is selected.</summary>
        public static bool IsCareerInScope(CareerPreset career)
        {
            var game = Selected;
            return game == null ||
                _careerGames.TryGetValue(career.Id, out var owner) && owner.Folder == game.Folder;
        }

        /// <summary>The folder a generated career's artwork is read from, or null for other careers.</summary>
        public static string GetCareerFolder(CareerPreset career)
        {
            return career != null && _careerGames.TryGetValue(career.Id, out var game) ? game.Folder : null;
        }

        /// <summary>
        /// Replaces the generated careers in <see cref="CareerPreset.Defaults"/> with one per game that
        /// has a <c>career.json</c>, using the songs found by the latest library scan.
        /// </summary>
        public static void RebuildCareers()
        {
            CareerPreset.Defaults.RemoveAll(career => _careerGames.ContainsKey(career.Id));
            _careerGames.Clear();

            var songsByLocation = new Dictionary<string, SongEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var song in SongContainer.Songs)
                songsByLocation.TryAdd(Path.GetFullPath(song.ActualLocation), song);

            foreach (var game in Games)
            {
                var file = Path.Combine(game.Folder, CAREER_FILE);
                if (!File.Exists(file))
                    continue;

                try
                {
                    var career = BuildCareer(game, JsonConvert.DeserializeObject<CareerFile>(File.ReadAllText(file)),
                        songsByLocation);
                    if (career == null)
                        continue;

                    CareerPreset.Defaults.Add(career);
                    _careerGames[career.Id] = game;
                }
                catch (Exception e)
                {
                    YargLogger.LogException(e, $"Failed to load base game career `{file}`!");
                }
            }
        }

        private static CareerPreset BuildCareer(BaseGame game, CareerFile data,
            Dictionary<string, SongEntry> songsByLocation)
        {
            var tiers = new List<CareerTier>();
            SongEntry firstSong = null;
            foreach (var tierData in data?.Tiers ?? new List<TierFile>())
            {
                var tier = new CareerTier
                {
                    Name = tierData.Name,
                    // Ids must be stable across launches, since saved progress refers to them.
                    Id = StableGuid($"{game.Name}/{tiers.Count}/{tierData.Name}"),
                    Songs = Array.Empty<CareerSong>(),
                    IsBonus = !string.Equals(tierData.Kind, "main", StringComparison.OrdinalIgnoreCase),
                    UnlockType = UnlockType.CompletionCount,
                };

                foreach (var songData in tierData.Songs ?? new List<SongFile>())
                {
                    if (string.IsNullOrEmpty(songData.File) ||
                        !songsByLocation.TryGetValue(Path.GetFullPath(Path.Combine(game.Folder, songData.File)),
                            out var song))
                        continue;

                    firstSong ??= song;
                    tier.AddSong(CareerSong.FromSongEntry(song, CareerSongIdentifier.SongHash));
                }

                if (tier.Songs.Length > 0)
                    tiers.Add(tier);
            }

            if (tiers.Count == 0)
                return null;

            var criteria = BaseGameCatalog.GetUnlockCriteria(tiers.Select(t => (t.Songs.Length, t.IsBonus)).ToList());
            for (int i = 0; i < tiers.Count; i++)
                tiers[i].UnlockCriteria = criteria[i];

            var name = string.IsNullOrWhiteSpace(data.CareerName) ? game.Name : data.CareerName;
            return new CareerPreset(StableGuid("basegame:" + game.Name), name, game.Name,
                Path.GetFileName(GetBackground(game)), firstSong?.Source.Original, true, tiers.ToArray());
        }

        private static Guid StableGuid(string text)
        {
            using var md5 = MD5.Create();
            return new Guid(md5.ComputeHash(Encoding.UTF8.GetBytes(text)));
        }

        private static void Load()
        {
            if (_state != null)
                return;

            _state = new State();
            try
            {
                if (File.Exists(StateFile))
                    _state = JsonConvert.DeserializeObject<State>(File.ReadAllText(StateFile)) ?? new State();
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to load base game selection!");
            }

            _state.Root ??= SettingsManager.Settings.SongFolders
                .Select(folder => Path.Combine(folder, DEFAULT_ROOT_FOLDER))
                .FirstOrDefault(Directory.Exists);
            _games = BaseGameCatalog.Discover(_state.Root);
        }

        private static void Save()
        {
            try
            {
                File.WriteAllText(StateFile, JsonConvert.SerializeObject(_state, Formatting.Indented));
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to save base game selection!");
            }

            Changed?.Invoke();
        }
    }
}
