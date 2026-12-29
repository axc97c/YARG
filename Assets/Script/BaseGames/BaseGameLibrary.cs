using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using YARG.Career;
using YARG.Core;
using YARG.Core.Logging;
using YARG.Core.Song;
using YARG.Helpers;
using YARG.Localization;
using YARG.Settings;
using YARG.Song;

namespace YARG.BaseGames
{
    /// <summary>The lists of sets the main menu's Set page opens.</summary>
    public enum SetCategory
    {
        GuitarHero,
        RockBand,
        /// <summary>Official games outside the two series, such as Band Hero.</summary>
        Other,
        /// <summary>Our own sets, whose careers list songs from the whole library.</summary>
        RockHero,
        PacksBelowExpert,
        PacksExpert,
        ChartersBelowExpert,
        ChartersExpert,
    }

    /// <summary>Song counts for a set, from the latest library scan.</summary>
    public class SetStats
    {
        public int Songs;
        /// <summary>Songs whose 5-fret guitar part has a chart below Expert.</summary>
        public int BelowExpert;
        /// <summary>Songs in the set's DLC folder, which <see cref="Songs"/> leaves out.</summary>
        public int Dlc;
        /// <summary>The source of one of the set's songs, for its icon. Null for our own sets, whose songs are from different ones.</summary>
        public string Source;
    }

    /// <summary>
    /// The song set picked on the main menu ("Everything" when none), which scopes the music library
    /// and career list. Also builds one career per set that has a <c>career.json</c> setlist.
    /// </summary>
    /// <remarks>
    /// Sets come from the song folder that holds "1 Official": "1 Official" itself, its "Guitar Hero",
    /// "Rock Band" and "Other" game folders, each "2 Packs" folder, the charters of
    /// "4 People", and "3 AutoChart" and "6 YARG" as one set each. "Rock Band Network" sits among the
    /// Rock Band games on disk, but is custom content here and no part of the official sets. Only official games, "2 Packs" and our own sets get careers.
    /// Our own sets have no song folder: they are the folders in "Data/sets" whose <c>career.json</c> has <c>ownSet</c>, and hold
    /// the songs in it, which stay part of their own sets.
    /// The career, highlights and artwork (<c>background.jpg/png</c>) of a set are in "Data/sets/&lt;its song folder's name&gt;",
    /// next to the Songs folder. Artwork falls back to the one of "1 Official". Copyrighted images never enter this repository.
    /// </remarks>
    public static class BaseGameLibrary
    {
        private const string OFFICIAL_FOLDER = "1 Official";
        private const string NETWORK_NAME = "Rock Band Network";
        private const string PACKS_FOLDER = "2 Packs";
        private const string AUTOCHART_FOLDER = "3 AutoChart";
        private const string CHARTERS_FOLDER = "4 People";
        private const string YARG_FOLDER = "6 YARG";
        private const string BELOW_EXPERT_ID = "everything-below-expert";
        private const string CAREER_FILE = "career.json";
        private static readonly string[] BackgroundFiles = { "background.jpg", "background.jpeg", "background.png" };

        private class State
        {
            public string Selected;
            public bool IncludeDlc = true;
        }

        private class CareerFile
        {
            public string CareerName;
            /// <summary>
            /// Whether this is a set of our own, without a song folder. Its song files are relative to the folder that holds "1 Official".
            /// </summary>
            public bool OwnSet;
            /// <summary>Share of the earlier main tiers' songs a tier needs completed to unlock.</summary>
            public int UnlockPercent = 100;
            /// <summary>Whether a locked tier can be opened by holding a button on the career page.</summary>
            public bool AllowManualUnlock;
            /// <inheritdoc cref="CareerPreset.SkipSongOn"/>
            public Difficulty? SkipSongOn;
            /// <inheritdoc cref="CareerPreset.Cash"/>
            public CareerCash Cash;
            /// <inheritdoc cref="CareerPreset.Instruments"/>
            public Instrument[] Instruments;
            /// <inheritdoc cref="CareerPreset.MinPlayers"/>
            public int Players = 1;
            public List<TierFile> Tiers;
        }

        private class TierFile
        {
            public string Name;
            public string Kind;
            /// <summary>The venues the tier plays in, by the names of <see cref="YARG.Tour.TourVenues"/>.</summary>
            public List<string> Venues;
            /// <summary>What opens the tier, if not the songs of the main tiers before it.</summary>
            public OpensFile Opens;
            /// <inheritdoc cref="CareerTier.Price"/>
            public int? Price;
            public List<SongFile> Songs;
        }

        /// <summary>One of these opens the tier.</summary>
        private class OpensFile
        {
            /// <summary>Number of finished tiers, in any order. 0 is open from the start.</summary>
            public int? Tiers;
            /// <summary>Number of stars in the whole career. Finishing the main tiers before it also opens the tier.</summary>
            public int? Stars;
            /// <summary>Name of the tier to finish.</summary>
            public string After;
        }

        private class SongFile
        {
            public string File;
            /// <summary>The band that plays the song: files in "Content/characters", without ".yargchar".</summary>
            public List<string> Characters;
            public bool Encore;
            public bool Boss;
            /// <summary>What opens the song in its tier, if it isn't open from the start.</summary>
            public SongOpensFile Opens;
            /// <inheritdoc cref="CareerSong.Price"/>
            public int? Price;
        }

        /// <summary>One of these opens the song.</summary>
        private class SongOpensFile
        {
            /// <summary>Number of finished songs among those before it in the tier.</summary>
            public int? Songs;
            /// <summary>Number of stars in the tier.</summary>
            public int? Stars;
            /// <summary>Number of stars in the whole career.</summary>
            public int? CareerStars;
        }

        private static State _state;
        private static string _officialFolder;
        private static BaseGame _official;
        private static BaseGame _belowExpert;
        /// <summary>Rock Band Network, YARG's own songs and the autocharted songs, as far as their folders exist.</summary>
        private static List<BaseGame> _otherCustom = new();
        private static BaseGame _network;
        private static List<BaseGame> _packs = new();
        private static List<BaseGame> _charters = new();
        private static Dictionary<SetCategory, List<BaseGame>> _categories = new();
        private static Dictionary<BaseGame, SetStats> _stats = new();
        /// <summary>The "all of this list" sets: one per category plus Custom Content, rebuilt with the song counts.</summary>
        private static List<BaseGame> _groups = new();
        private static readonly Dictionary<Guid, BaseGame> _careerGames = new();
        private static readonly HashSet<Guid> _manualUnlockCareers = new();
        private static readonly Dictionary<Guid, List<string>> _missingSongs = new();
        private static readonly Dictionary<Guid, List<string>> _tierVenues = new();
        private static readonly Dictionary<(BaseGame Set, HashWrapper Song), List<string>> _songCharacters = new();

        private static string StateFile => Path.Combine(PathHelper.PersistentDataPath, "basegames.json");

        /// <summary>Raised after the selected set or DLC option changes.</summary>
        public static event Action Changed;

        /// <summary>Everything in "1 Official", DLC included.</summary>
        public static BaseGame OfficialSet
        {
            get
            {
                Load();
                return _official;
            }
        }

        /// <summary>Every song with a 5-fret guitar chart below Expert.</summary>
        public static BaseGame BelowExpertSet
        {
            get
            {
                Load();
                return _belowExpert;
            }
        }

        /// <summary>The Custom Content sets outside the pack and charter lists: Rock Band Network, YARG and Autocharter.</summary>
        public static IReadOnlyList<BaseGame> OtherCustomSets
        {
            get
            {
                Load();
                return _otherCustom;
            }
        }

        /// <summary>The Guitar Hero or Rock Band game a song is from, Rock Band Network and DLC included; null for other songs.</summary>
        public static BaseGame GetGame(SongEntry song)
        {
            Load();
            return _categories.Values.SelectMany(sets => sets)
                .Append(_network)
                .FirstOrDefault(game => game != null && BaseGameCatalog.IsInScope(song.ActualLocation, game, true));
        }

        /// <summary>The sets listed under a category, leaving out any without scanned songs.</summary>
        public static IReadOnlyList<BaseGame> GetSets(SetCategory category)
        {
            Load();
            var sets = category switch
            {
                SetCategory.PacksBelowExpert => _packs.Where(IsPackBelowExpert),
                SetCategory.PacksExpert => _packs.Where(pack => !IsPackBelowExpert(pack)),
                SetCategory.ChartersBelowExpert => _charters.Where(IsPackBelowExpert),
                SetCategory.ChartersExpert => _charters.Where(charter => !IsPackBelowExpert(charter)),
                _ => _categories.GetValueOrDefault(category) ?? new List<BaseGame>(),
            };
            return sets.Where(set => GetStats(set).Songs > 0).ToList();
        }

        public static SetStats GetStats(BaseGame game)
        {
            Load();
            return game != null && _stats.TryGetValue(game, out var stats) ? stats : new SetStats();
        }

        /// <summary>The selected set, or null for "Everything".</summary>
        public static BaseGame Selected
        {
            get
            {
                Load();
                return AllSets().FirstOrDefault(game =>
                    string.Equals(game.Id, _state.Selected, StringComparison.OrdinalIgnoreCase));
            }
        }

        /// <summary>Whether an official game's DLC folder is part of it when selected.</summary>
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

        /// <summary>Songs outside the selected set are hidden by this; null when "Everything" is selected.</summary>
        public static Func<SongEntry, bool> ScopePredicate
        {
            get
            {
                var game = Selected;
                return game == null ? null : GetScope(game, _state.IncludeDlc);
            }
        }

        private static Func<SongEntry, bool> GetScope(BaseGame game, bool includeDlc) =>
            game.Filter ?? (song => BaseGameCatalog.IsInScope(song.ActualLocation, game, includeDlc));

        public static string GetDisplayName(BaseGame game) => game.DisplayName;

        public static void Select(BaseGame game)
        {
            Load();
            _state.Selected = game?.Id;
            Save();
        }

        /// <summary>
        /// The background image for a set (or for "Everything" when null): its own, or else the standard one. The picture of
        /// the official sets is only for when the game has no standard pictures.
        /// </summary>
        public static string GetBackground(BaseGame game)
        {
            Load();
            return (game == _official ? null : GetOwnBackground(game?.Folder)) ??
                SetArtwork.GetStandardPicture("background") ?? GetOwnBackground(_officialFolder);
        }

        private static string GetOwnBackground(string songFolder) =>
            GetSetFolder(songFolder) is { } folder
                ? BackgroundFiles.Select(name => Path.Combine(folder, name)).FirstOrDefault(File.Exists)
                : null;

        /// <summary>Where the files about a set are, given the folder with its songs; null if there is no place for any set.</summary>
        public static string GetSetFolder(string songFolder) =>
            songFolder != null && LibraryFolders.FindData("sets") is { } sets
                ? Path.Combine(sets, Path.GetFileName(songFolder))
                : null;

        /// <summary>
        /// The set's back-of-the-box song highlights from <c>highlights.txt</c>, one
        /// "Artist|Title" per line. Without that file, its five hardest songs on guitar.
        /// </summary>
        public static List<(string Artist, string Title)> GetHighlights(BaseGame game)
        {
            if (game.Folder == null)
                return new List<(string, string)>();

            var path = Path.Combine(GetSetFolder(game.Folder) ?? "", "highlights.txt");
            if (File.Exists(path))
            {
                return File.ReadAllLines(path)
                    .Select(line => line.Split('|'))
                    .Where(parts => parts.Length == 2)
                    .Select(parts => (parts[0].Trim(), parts[1].Trim()))
                    .ToList();
            }

            return SongContainer.Songs
                .Where(GetScope(game, false))
                .OrderByDescending(song => song[Instrument.FiveFretGuitar].Intensity)
                .ThenBy(song => song.Name.SortStr)
                .Take(5)
                .Select(song => (song.Artist.Original, song.Name.Original))
                .ToList();
        }

        /// <summary>Whether a career is shown while the current set is selected.</summary>
        public static bool IsCareerInScope(CareerPreset career)
        {
            var game = Selected;
            if (game == null)
                return true;

            // "Everything (no Expert only)" keeps the careers of sets that are mostly below Expert, the same
            // test that splits the pack lists, so expert-only packs' careers drop out.
            if (game == _belowExpert)
                return !_careerGames.TryGetValue(career.Id, out var set) || IsPackBelowExpert(set);

            return _careerGames.TryGetValue(career.Id, out var owner) &&
                (game.Folders.Contains(owner.Folder) || BaseGameCatalog.IsInScope(owner.Folder, game, false));
        }

        /// <summary>The folder a generated career's artwork is read from, or null for other careers.</summary>
        public static string GetCareerFolder(CareerPreset career)
        {
            return career != null && _careerGames.TryGetValue(career.Id, out var game) ? GetSetFolder(game.Folder) : null;
        }

        /// <summary>The set a generated career was built from, or null for other careers.</summary>
        public static BaseGame GetCareerSet(CareerPreset career)
        {
            return career != null && _careerGames.TryGetValue(career.Id, out var game) ? game : null;
        }

        /// <summary>
        /// The venues and characters that random choices are limited to (see <see cref="BaseGameCatalog.GetAssets"/>):
        /// those of the career's game, or outside a career of the selected set. Empty when there is no limit.
        /// </summary>
        public static (string[] Venues, string[] Characters) GetAssets(CareerContext career)
        {
            var set = career == null ? Selected : _careerGames.GetValueOrDefault(career.CareerId);
            foreach (var (category, games) in _categories)
            {
                if (set != null && (games.Contains(set) || set == GetGroup(category)))
                    return BaseGameCatalog.GetAssets(category, games.Contains(set) ? set.Name : null);
            }

            return (Array.Empty<string>(), Array.Empty<string>());
        }

        /// <summary>
        /// The official games whose pictures the screens show (see <see cref="SetArtwork"/>): the career's game, or outside a
        /// career the selected game, or all games of the selected series. Empty for other sets.
        /// </summary>
        /// <remarks>Goes by the saved selection, so that it also works before the songs are scanned.</remarks>
        public static IReadOnlyList<BaseGame> GetPictureGames(CareerContext career)
        {
            Load();
            foreach (var (category, games) in _categories)
            {
                if (career == null && _state.Selected == GetGroupId(category))
                    return games;

                var game = games.Find(career == null
                    ? game => string.Equals(game.Id, _state.Selected, StringComparison.OrdinalIgnoreCase)
                    : game => game == _careerGames.GetValueOrDefault(career.CareerId));
                if (game != null)
                    return new[] { game };
            }

            return Array.Empty<BaseGame>();
        }

        /// <summary>The names of the venues that the career's file gives the tier being played, none if it doesn't.</summary>
        public static IReadOnlyList<string> GetTierVenues(CareerContext career) =>
            career != null && _tierVenues.TryGetValue(career.TierId, out var venues) ? venues : Array.Empty<string>();

        /// <summary>
        /// The characters that a set's file gives the song, by file name, none if it doesn't. Only while the career of that set
        /// is played, or outside a career while the set is selected.
        /// </summary>
        public static IReadOnlyList<string> GetSongCharacters(SongEntry song, CareerContext career) =>
            GetPictureGames(career).Select(set => _songCharacters.GetValueOrDefault((set, song.Hash)))
                .FirstOrDefault(characters => characters != null) ?? (IReadOnlyList<string>) Array.Empty<string>();

        /// <summary>Whether the career's file lets a locked tier be opened by hand.</summary>
        public static bool AllowsManualUnlock(CareerPreset career)
        {
            return career != null && _manualUnlockCareers.Contains(career.Id);
        }

        /// <summary>
        /// The file names of songs in a set's <c>career.json</c> that aren't in the library, because they are gone or
        /// hidden by a setting. For a career these are the ones in its main tiers.
        /// </summary>
        public static IReadOnlyList<string> GetMissingSongs(Guid careerOrTierId) =>
            _missingSongs.TryGetValue(careerOrTierId, out var songs) ? songs : Array.Empty<string>();

        /// <summary>
        /// Re-reads the sets and their song counts after a library scan, and replaces the generated
        /// careers in <see cref="CareerPreset.Defaults"/> with those of the sets that have a <c>career.json</c>.
        /// </summary>
        public static void RebuildCareers()
        {
            Load();
            Discover();
            CountSongs();

            CareerPreset.Defaults.RemoveAll(career => _careerGames.ContainsKey(career.Id));
            _careerGames.Clear();
            _manualUnlockCareers.Clear();
            _missingSongs.Clear();
            _tierVenues.Clear();
            _songCharacters.Clear();

            var songsByLocation = new Dictionary<string, SongEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var song in SongContainer.Songs)
                songsByLocation.TryAdd(Path.GetFullPath(song.ActualLocation), song);

            foreach (var game in _categories.Values.SelectMany(sets => sets).Concat(_packs))
            {
                var folder = GetSetFolder(game.Folder) ?? "";
                if (!File.Exists(Path.Combine(folder, CAREER_FILE)))
                    continue;

                // "career.bass.json" and the like are more careers of the same set
                foreach (var file in Directory.GetFiles(folder, "career*.json").OrderBy(path => Path.GetFileName(path) != CAREER_FILE)
                    .ThenBy(path => path, StringComparer.OrdinalIgnoreCase))
                {
                    try
                    {
                        var data = JsonConvert.DeserializeObject<CareerFile>(File.ReadAllText(file));
                        var career = BuildCareer(game, data, songsByLocation, Path.GetFileNameWithoutExtension(file)["career".Length..]);
                        if (career == null)
                            continue;

                        CareerPreset.Defaults.Add(career);
                        _careerGames[career.Id] = game;
                        if (data.AllowManualUnlock)
                            _manualUnlockCareers.Add(career.Id);
                    }
                    catch (Exception e)
                    {
                        YargLogger.LogException(e, $"Failed to load set career `{file}`!");
                    }
                }
            }
        }

        private static CareerPreset BuildCareer(BaseGame game, CareerFile data,
            Dictionary<string, SongEntry> songsByLocation, string key = "")
        {
            var id = StableGuid("basegame:" + game.Name + key);
            var songFolder = data is { OwnSet: true } ? Path.GetDirectoryName(_officialFolder) : game.Folder;
            var tiers = new List<CareerTier>();
            var rules = new List<OpensFile>();
            SongEntry firstSong = null;
            foreach (var tierData in data?.Tiers ?? new List<TierFile>())
            {
                var tier = new CareerTier
                {
                    Name = tierData.Name,
                    // Ids must be stable across launches, since saved progress refers to them.
                    Id = StableGuid($"{game.Name}{key}/{tiers.Count}/{tierData.Name}"),
                    Songs = Array.Empty<CareerSong>(),
                    IsBonus = !string.Equals(tierData.Kind, "main", StringComparison.OrdinalIgnoreCase),
                    UnlockType = UnlockType.CompletionCount,
                    CountsWhenBonus = tierData.Opens != null,
                    Price = tierData.Price,
                };
                if (tierData.Venues != null)
                    _tierVenues[tier.Id] = tierData.Venues;

                foreach (var songData in tierData.Songs ?? new List<SongFile>())
                {
                    if (string.IsNullOrEmpty(songData.File))
                        continue;

                    if (!songsByLocation.TryGetValue(Path.GetFullPath(Path.Combine(songFolder, songData.File)),
                            out var song))
                    {
                        AddMissing(tier.Id, songData.File);
                        if (!tier.IsBonus)
                            AddMissing(id, songData.File);
                        continue;
                    }

                    firstSong ??= song;
                    if (songData.Characters != null)
                        _songCharacters[(game, song.Hash)] = songData.Characters;
                    var careerSong = CareerSong.FromSongEntry(song, CareerSongIdentifier.SongHash);
                    careerSong.IsEncore = songData.Encore;
                    careerSong.IsBoss = songData.Boss;
                    careerSong.OpensAfterSongs = songData.Opens?.Songs;
                    careerSong.OpensAtTierStars = songData.Opens?.Stars;
                    careerSong.OpensAtCareerStars = songData.Opens?.CareerStars;
                    careerSong.Price = songData.Price;
                    tier.AddSong(careerSong);
                }

                if (tier.Songs.Length > 0)
                {
                    tiers.Add(tier);
                    rules.Add(tierData.Opens);
                }
            }

            if (tiers.Count == 0)
                return null;

            var criteria = BaseGameCatalog.GetUnlockCriteria(
                tiers.Select(t => (t.Songs.Length, t.IsBonus)).ToList(), data.UnlockPercent);
            for (int i = 0; i < tiers.Count; i++)
            {
                tiers[i].UnlockCriteria = criteria[i];
                ApplyRule(tiers[i], rules[i]);
            }

            var name = string.IsNullOrWhiteSpace(data.CareerName) ? game.DisplayName : data.CareerName;
            return new CareerPreset(id, name, game.DisplayName,
                Path.GetFileName(GetOwnBackground(game.Folder)), data.OwnSet ? null : firstSong?.Source.Original, true, tiers.ToArray())
            {
                SkipSongOn = data.SkipSongOn,
                Version = tiers.Any(tier => tier.Songs.Any(song => song.Price != null)) ? CareerPreset.VERSION_WITH_SONG_PRICES : 1,
                Cash = data.Cash,
                Instruments = data.Instruments,
                MinPlayers = data.Players,
                IsExtra = key != "",
            };

            void ApplyRule(CareerTier tier, OpensFile rule)
            {
                int after = rule?.After == null ? 0 : tiers.FindIndex(other => other.Name == rule.After) + 1;
                if (after > 0)
                {
                    tier.UnlockType = UnlockType.TierFinished;
                    tier.UnlockCriteria = after;
                }
                else if (rule?.Stars != null)
                {
                    tier.UnlockType = UnlockType.StarCount;
                    tier.UnlockSongs = tier.IsBonus ? null : tier.UnlockCriteria;
                    tier.UnlockCriteria = rule.Stars.Value;
                }
                else if (rule?.Tiers != null)
                {
                    tier.UnlockType = UnlockType.TierCount;
                    tier.UnlockCriteria = rule.Tiers.Value;
                }
            }

            void AddMissing(Guid careerOrTierId, string file)
            {
                if (!_missingSongs.TryGetValue(careerOrTierId, out var songs))
                    _missingSongs[careerOrTierId] = songs = new List<string>();
                songs.Add(Path.GetFileNameWithoutExtension(file));
            }
        }

        /// <summary>Whether a pack or charter set goes in its "no expert only" list (the 80% rule).</summary>
        private static bool IsPackBelowExpert(BaseGame pack)
        {
            var stats = GetStats(pack);
            return BaseGameCatalog.IsMostlyBelowExpert(stats.Songs, stats.BelowExpert);
        }

        private static IEnumerable<BaseGame> AllSets()
        {
            return new[] { _official, _belowExpert }
                .Where(game => game != null)
                .Concat(_otherCustom)
                .Concat(_groups)
                .Concat(_categories.Values.SelectMany(sets => sets))
                .Concat(_packs)
                .Concat(_charters);
        }

        private static Guid StableGuid(string text)
        {
            using var md5 = MD5.Create();
            return new Guid(md5.ComputeHash(Encoding.UTF8.GetBytes(text)));
        }

        /// <summary>Finds the sets on disk, under the first song folder that holds "1 Official".</summary>
        private static void Discover()
        {
            var root = SettingsManager.Settings.SongFolders
                .FirstOrDefault(folder => Directory.Exists(Path.Combine(folder, OFFICIAL_FOLDER)));
            _official = null;
            _officialFolder = null;
            _network = null;
            _otherCustom = new List<BaseGame>();
            _packs = new List<BaseGame>();
            _charters = new List<BaseGame>();
            _categories = new Dictionary<SetCategory, List<BaseGame>>
            {
                [SetCategory.GuitarHero] = new(),
                [SetCategory.RockBand] = new(),
                [SetCategory.Other] = new(),
                [SetCategory.RockHero] = new(),
            };
            _belowExpert = new BaseGame(BELOW_EXPERT_ID, BELOW_EXPERT_ID,
                Localize.Key("Menu.Main.BaseGame.EverythingBelowExpert"), Array.Empty<string>(),
                filter: BaseGameCatalog.IsBelowExpert);
            if (root == null)
                return;

            _officialFolder = Path.Combine(root, OFFICIAL_FOLDER);
            _categories[SetCategory.GuitarHero] = BaseGameCatalog.Discover(Path.Combine(_officialFolder, "Guitar Hero"));
            _categories[SetCategory.RockBand] = BaseGameCatalog.Discover(Path.Combine(_officialFolder, "Rock Band"));
            _categories[SetCategory.Other] = BaseGameCatalog.Discover(Path.Combine(_officialFolder, "Other"));
            _network = _categories[SetCategory.RockBand].Find(game => game.Name == NETWORK_NAME);
            if (_network != null)
            {
                _categories[SetCategory.RockBand].Remove(_network);
                _otherCustom.Add(_network);
            }
            _categories[SetCategory.RockHero] = DiscoverOwnSets(root);
            _official = new BaseGame("official", OFFICIAL_FOLDER, Localize.Key("Menu.Main.BaseGame.OfficialSets"),
                new[] { _officialFolder }, excludedFolder: _network?.Folder);
            _charters = BaseGameCatalog.DiscoverCharters(Path.Combine(root, CHARTERS_FOLDER));
            _packs = BaseGameCatalog.DiscoverPacks(Path.Combine(root, PACKS_FOLDER));

            AddOther("yarg", YARG_FOLDER, "YARG");
            AddOther("autochart", AUTOCHART_FOLDER, Localize.Key("Menu.Main.BaseGame.Autocharter"));

            void AddOther(string id, string name, string displayName)
            {
                var folder = Path.Combine(root, name);
                if (Directory.Exists(folder))
                    _otherCustom.Add(new BaseGame(id, name, displayName, new[] { folder }));
            }
        }

        /// <summary>Finds the sets of our own, which are in "Data/sets" only. Their careers have songs from all over <paramref name="root"/>.</summary>
        private static List<BaseGame> DiscoverOwnSets(string root)
        {
            var sets = new List<BaseGame>();
            if (LibraryFolders.FindData("sets") is not { } data)
                return sets;

            foreach (var folder in Directory.GetDirectories(data).OrderBy(folder => folder, StringComparer.OrdinalIgnoreCase))
            {
                var file = Path.Combine(folder, CAREER_FILE);
                if (!File.Exists(file))
                    continue;

                try
                {
                    var career = JsonConvert.DeserializeObject<CareerFile>(File.ReadAllText(file));
                    if (career is not { OwnSet: true })
                        continue;

                    var songs = (career.Tiers ?? new List<TierFile>())
                        .SelectMany(tier => tier.Songs ?? new List<SongFile>())
                        .Where(song => !string.IsNullOrEmpty(song.File))
                        .Select(song => Path.GetFullPath(Path.Combine(root, song.File)))
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var name = Path.GetFileName(folder);
                    sets.Add(new BaseGame(folder, name, string.IsNullOrWhiteSpace(career.CareerName) ? name : career.CareerName,
                        new[] { folder }, filter: song => songs.Contains(Path.GetFullPath(song.ActualLocation))));
                }
                catch (Exception e)
                {
                    YargLogger.LogException(e, $"Failed to load set career `{file}`!");
                }
            }

            return sets;
        }

        /// <summary>Counts each set's songs in one pass, finding a song's set from its nearest set folder.</summary>
        private static void CountSongs()
        {
            var stats = new Dictionary<BaseGame, SetStats>();
            var byFolder = new Dictionary<string, (BaseGame Set, bool Dlc)>(StringComparer.OrdinalIgnoreCase);
            var folderSets = _categories.Values.SelectMany(sets => sets).Concat(_packs).Concat(_charters)
                .Concat(_otherCustom);
            foreach (var set in folderSets)
            {
                stats[set] = new SetStats();
                foreach (var folder in set.Folders)
                    byFolder[folder] = (set, false);
                if (set.DlcFolder != null)
                    byFolder[set.DlcFolder] = (set, true);
            }

            var official = new SetStats();
            var belowExpert = new SetStats();
            foreach (var song in SongContainer.Songs)
            {
                bool below = BaseGameCatalog.IsBelowExpert(song);
                if (below)
                    belowExpert.Songs++;

                if (_officialFolder != null && BaseGameCatalog.IsInScope(song.ActualLocation, _official, false))
                {
                    official.Songs++;
                    if (below)
                        official.BelowExpert++;
                }

                for (var dir = song.ActualLocation; !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
                {
                    if (!byFolder.TryGetValue(dir, out var match))
                        continue;

                    var setStats = stats[match.Set];
                    setStats.Source ??= song.Source.Original;
                    if (match.Dlc)
                    {
                        setStats.Dlc++;
                    }
                    else
                    {
                        setStats.Songs++;
                        if (below)
                            setStats.BelowExpert++;
                    }
                    break;
                }
            }

            // On top of the above, because their songs also count for the sets they come from
            foreach (var set in _categories[SetCategory.RockHero])
            {
                foreach (var song in SongContainer.Songs.Where(set.Filter))
                {
                    stats[set].Songs++;
                    if (BaseGameCatalog.IsBelowExpert(song))
                        stats[set].BelowExpert++;
                }
            }

            belowExpert.BelowExpert = belowExpert.Songs;
            if (_official != null)
                stats[_official] = official;
            stats[_belowExpert] = belowExpert;
            _stats = stats;
            BuildGroups();
        }

        private const string CUSTOM_CONTENT_ID = "group-custom-content";

        /// <summary>
        /// Builds the sets that hold every set of a list (and everything in Custom Content). They
        /// need the song counts, since the 80% rule decides which pack list a pack is in.
        /// </summary>
        private static void BuildGroups()
        {
            BaseGame Group(string id, string labelKey, IEnumerable<BaseGame> sets)
            {
                // DLC folders are included, as for "Official Sets".
                var folders = sets
                    .SelectMany(set => set.DlcFolder != null ? set.Folders.Append(set.DlcFolder) : set.Folders)
                    .ToList();
                var filters = sets.Where(set => set.Filter != null).Select(set => set.Filter).ToList();
                return new BaseGame(id, id, Localize.Key("Menu.Main.BaseGame." + labelKey), folders,
                    filter: filters.Count > 0 ? song => filters.Any(filter => filter(song)) : null);
            }

            var all = (SetCategory[]) Enum.GetValues(typeof(SetCategory));
            _groups = all
                .Select(category => Group(GetGroupId(category), category.ToString(), GetSets(category)))
                .Append(Group(CUSTOM_CONTENT_ID, "CustomContent",
                    all.Where(category => category is not (SetCategory.GuitarHero or SetCategory.RockBand or SetCategory.Other or SetCategory.RockHero))
                        .SelectMany(GetSets).Concat(_otherCustom)))
                .ToList();
        }

        private static string GetGroupId(SetCategory category) => "group-" + category.ToString().ToLowerInvariant();

        /// <summary>The set holding every set of <paramref name="category"/>.</summary>
        public static BaseGame GetGroup(SetCategory category)
        {
            Load();
            return _groups.FirstOrDefault(group => group.Id == GetGroupId(category));
        }

        /// <summary>The set holding everything in Custom Content: packs, charters and <see cref="OtherCustomSets"/>.</summary>
        public static BaseGame CustomContentSet
        {
            get
            {
                Load();
                return _groups.FirstOrDefault(group => group.Id == CUSTOM_CONTENT_ID);
            }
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
                YargLogger.LogException(e, "Failed to load set selection!");
            }

            Discover();
        }

        private static void Save()
        {
            try
            {
                File.WriteAllText(StateFile, JsonConvert.SerializeObject(_state, Formatting.Indented));
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to save set selection!");
            }

            Changed?.Invoke();
        }
    }
}
