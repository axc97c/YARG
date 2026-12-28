using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using YARG.Core;
using YARG.Core.Song;

namespace YARG.BaseGames
{
    /// <summary>
    /// A set of songs picked on the main menu: an official game folder (with its optional
    /// "&lt;name&gt; DLC" sibling), a pack, a charter's folders, or songs chosen by <see cref="Filter"/> (a set of our own, for one).
    /// </summary>
    public sealed class BaseGame
    {
        /// <summary>Saved as the selection, so it must stay the same across launches.</summary>
        public string Id { get; }
        /// <summary>The folder name; career ids are derived from it.</summary>
        public string Name { get; }
        public string DisplayName { get; }
        /// <summary>The main folder, whose name the set's files in "Data/sets" go by; null for "no expert only".
        /// A set of our own has no songs in a folder, and this is its folder in "Data/sets" itself.</summary>
        public string Folder => Folders.Count > 0 ? Folders[0] : null;
        public IReadOnlyList<string> Folders { get; }
        public string DlcFolder { get; }
        /// <summary>A folder inside <see cref="Folders"/> whose songs are not part of the set, if any.</summary>
        public string ExcludedFolder { get; }
        /// <summary>Picks the set's songs instead of <see cref="Folders"/>; null for folder sets.</summary>
        public Func<SongEntry, bool> Filter { get; }

        public BaseGame(string name, string folder, string dlcFolder)
            : this(folder, name, BaseGameCatalog.GetDisplayName(name), new[] { folder }, dlcFolder)
        {
        }

        public BaseGame(string id, string name, string displayName, IReadOnlyList<string> folders,
            string dlcFolder = null, Func<SongEntry, bool> filter = null, string excludedFolder = null)
        {
            Id = id;
            Name = name;
            DisplayName = displayName;
            Folders = folders;
            DlcFolder = dlcFolder;
            Filter = filter;
            ExcludedFolder = excludedFolder;
        }
    }

    /// <summary>
    /// Pure helpers for finding song sets on disk and scoping songs to them (no Unity dependencies).
    /// </summary>
    public static class BaseGameCatalog
    {
        public const string DLC_SUFFIX = " DLC";

        // The Rock Band games share venues, which are installed once: under RB3_ if Rock Band 3 supplied them, else under RB2_.
        // The lists come from the games' own files (docs/original-careers.md).
        private static readonly string[] _rockBand1Venues =
        {
            "RB2_BayCityTheater", "RB2_BennelongOperaHouse", "RB2_BibliothequeMorte", "RB2_EmpireSquareGarden",
            "RB2_GorillaDome", "RB2_HancockTheater", "RB2_IlBlueDive", "RB2_IlGrandeTeatroDellaRoccia",
            "RB2_Klauragdalsholl", "RB2_LaSalleDeBalRoyale", "RB2_PalaceHotelBallroom", "RB2_PenfoldDome",
            "RB2_RanstadTheater", "RB2_SwedisphereTheater", "RB2_TheRails", "RB2_TheSaltHouse",
            "RB2_TheSealthTheater", "RB2_TheSnakePit", "RB2_TheUnderground", "RB3_AlicesFreeLoveCafe",
            "RB3_CharlesPub", "RB3_DasKrapfentheater", "RB3_DeMagischeTuin", "RB3_DiscotecaDiLuce",
            "RB3_DynamitePalace", "RB3_ElOcho", "RB3_GasWorksTavern", "RB3_HeebieJeebies", "RB3_JimmyAstros",
            "RB3_KlubWeisbrot", "RB3_MjolnirLodge", "RB3_OrionLounge", "RB3_RampArts", "RB3_RocheDePlanete",
            "RB3_SavilleRow", "RB3_StockholmSynthdrome", "RB3_TheEstablishment", "RB3_TheQuarterHole",
            "RB3_TheRockacabana", "RB3_TheWall", "RB3_WilshireForum",
        };

        private static readonly string[] _rockBand2Venues = _rockBand1Venues.Concat(new[]
        {
            "RB2_Catedral22", "RB2_CircoDeMusica", "RB2_LeMaisonScramme", "RB2_ShengLiStadium",
            "RB2_SullivanSquare", "RB2_TheManor", "RB3_504Cypress", "RB3_AbazanArena", "RB3_CheapShotRecords",
            "RB3_ChronosClub", "RB3_EchoHangar", "RB3_Gasolina", "RB3_SweatysBBQ", "RB3_TeatroFantasma",
            "RB3_TheBisonRoom",
        }).ToArray();

        private static readonly string[] _rockBand3Venues = { "RB3", "RB2_GorillaDome", "RB2_PenfoldDome", "RB2_TheManor", "RB2_TheSnakePit" };

        private const string LEGO = "Rock Band LEGO";
        private static readonly string[] _legoVenues = { "LRB" };

        /// <summary>
        /// The official games with venues or characters of their own, or that share another game's: what the file names of
        /// the venues start with, and the game that the characters have as their description.
        /// </summary>
        private static readonly (SetCategory Category, string Set, string[] Venues, string[] Characters)[] _assets =
        {
            (SetCategory.GuitarHero, "Guitar Hero", new[] { "GH1" }, new[] { "Guitar Hero 1" }),
            (SetCategory.GuitarHero, "Guitar Hero 2", new[] { "GH2" }, new[] { "Guitar Hero 2" }),
            (SetCategory.GuitarHero, "Guitar Hero Encore Rocks the 80s", new[] { "GH2" }, new[] { "Guitar Hero 2" }),
            (SetCategory.GuitarHero, "Guitar Hero 3", new[] { "GH3" }, new[] { "Guitar Hero 3" }),
            (SetCategory.GuitarHero, "Guitar Hero Aerosmith", new[] { "GHA" }, new[] { "Guitar Hero Aerosmith" }),
            (SetCategory.GuitarHero, "Guitar Hero 4 World Tour", new[] { "GHWT" }, new[] { "Guitar Hero World Tour" }),
            (SetCategory.GuitarHero, "Guitar Hero Metallica", new[] { "GHM" }, new[] { "Guitar Hero Metallica" }),
            // Has only five characters of its own
            (SetCategory.GuitarHero, "Guitar Hero Smash Hits", new[] { "GHSH" }, new[] { "Guitar Hero Smash Hits", "Guitar Hero World Tour" }),
            (SetCategory.GuitarHero, "Guitar Hero Van Halen", new[] { "GHVH" }, new[] { "Guitar Hero Van Halen" }),
            (SetCategory.GuitarHero, "Guitar Hero 5", new[] { "GH5" }, new[] { "Guitar Hero 5" }),
            (SetCategory.GuitarHero, "Guitar Hero 6 Warriors of Rock", new[] { "WOR" }, new[] { "Guitar Hero Warriors of Rock" }),
            (SetCategory.RockBand, "Rock Band 1", _rockBand1Venues, new[] { "Rock Band 1" }),
            (SetCategory.RockBand, "Rock Band 2", _rockBand2Venues, new[] { "Rock Band 2" }),
            (SetCategory.RockBand, "Rock Band 3", _rockBand3Venues, new[] { "Rock Band 3" }),
            (SetCategory.RockBand, "Rock Band Green Day", new[] { "GDRB" }, new[] { "Green Day Rock Band" }),
            (SetCategory.RockBand, LEGO, _legoVenues, new[] { "Lego Rock Band" }),
        };

        /// <summary>
        /// Which venues (see <see cref="IsVenueOf"/>) and characters (by the game in their description) suit an official
        /// game, or all games of its category when <paramref name="set"/> is null. Empty for games without any. Lego only
        /// suits its own set.
        /// </summary>
        public static (string[] Venues, string[] Characters) GetAssets(SetCategory category, string set)
        {
            var games = _assets.Where(game => game.Category == category && (set == null ? game.Set != LEGO : game.Set == set)).ToList();
            return (games.SelectMany(game => game.Venues).Distinct().ToArray(),
                games.SelectMany(game => game.Characters).Distinct().ToArray());
        }

        /// <summary>Whether a venue file is from one of the games, given what their file names start with.</summary>
        public static bool IsVenueOf(string file, IEnumerable<string> venues) =>
            file != null && venues.Any(venue => Path.GetFileName(file).StartsWith(venue + "_", StringComparison.OrdinalIgnoreCase));

        public static bool IsLegoVenue(string file) => IsVenueOf(file, _legoVenues);

        /// <summary>
        /// Lists each subfolder of <paramref name="root"/> as a game, sorted by name. Folders named
        /// "&lt;game&gt; DLC" are attached to their game instead of being listed on their own.
        /// </summary>
        public static List<BaseGame> Discover(string root)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                return new List<BaseGame>();

            return Directory.GetDirectories(root)
                .Where(dir => !dir.EndsWith(DLC_SUFFIX, StringComparison.OrdinalIgnoreCase))
                .OrderBy(dir => Path.GetFileName(dir), StringComparer.OrdinalIgnoreCase)
                .Select(dir => new BaseGame(Path.GetFileName(dir), dir,
                    Directory.Exists(dir + DLC_SUFFIX) ? dir + DLC_SUFFIX : null))
                .ToList();
        }

        /// <summary>
        /// Lists each subfolder of <paramref name="root"/> as a set of its own, sorted by name, with
        /// "_s" shown as "'s" (folder names can't hold the apostrophe some packs were named with).
        /// </summary>
        public static List<BaseGame> DiscoverPacks(string root)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                return new List<BaseGame>();

            return Directory.GetDirectories(root)
                .OrderBy(dir => Path.GetFileName(dir), StringComparer.OrdinalIgnoreCase)
                .Select(dir => new BaseGame(dir, Path.GetFileName(dir),
                    Path.GetFileName(dir).Replace("_s ", "'s "), new[] { dir }))
                .ToList();
        }

        /// <summary>
        /// One set per charter across <paramref name="roots"/>: folders whose charter names match
        /// (such as "Shama_s Charts" in two roots) are merged. Sorted by charter name.
        /// </summary>
        public static List<BaseGame> DiscoverCharters(params string[] roots)
        {
            return roots.Where(Directory.Exists)
                .SelectMany(Directory.GetDirectories)
                .GroupBy(dir => GetCharterName(Path.GetFileName(dir)), StringComparer.OrdinalIgnoreCase)
                .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
                .Select(group => new BaseGame("charter:" + group.Key, group.Key, group.Key, group.ToList()))
                .ToList();
        }

        /// <summary>The charter a folder holds, so "Shama_s Charts" and "Lowlander2's CH Charts" show the name alone.</summary>
        public static string GetCharterName(string folderName)
        {
            return Regex.Replace(folderName, @"(_s|'s)( CH)? Charts$", "");
        }

        /// <summary>Whether a song's 5-fret guitar part has any chart below Expert.</summary>
        public static bool IsBelowExpert(DifficultyMask guitar)
        {
            const DifficultyMask BELOW_EXPERT = DifficultyMask.Beginner | DifficultyMask.Easy |
                DifficultyMask.Medium | DifficultyMask.Hard;
            return (guitar & BELOW_EXPERT) != 0;
        }

        public static bool IsBelowExpert(SongEntry song) => IsBelowExpert(song[Instrument.FiveFretGuitar].Difficulties);

        /// <summary>Whether a pack counts as "no expert only": at least 80% of its songs chart guitar below Expert.</summary>
        public static bool IsMostlyBelowExpert(int songs, int belowExpert)
        {
            return songs > 0 && belowExpert * 5 >= songs * 4;
        }

        /// <summary>
        /// Whether a song at <paramref name="location"/> belongs to <paramref name="game"/>; a null game
        /// means "Everything" and includes all songs.
        /// </summary>
        public static bool IsInScope(string location, BaseGame game, bool includeDlc)
        {
            if (game == null)
                return true;
            if (string.IsNullOrEmpty(location))
                return false;
            if (game.ExcludedFolder != null && IsUnder(location, game.ExcludedFolder))
                return false;

            return game.Folders.Any(folder => IsUnder(location, folder)) ||
                includeDlc && game.DlcFolder != null && IsUnder(location, game.DlcFolder);
        }

        /// <summary>
        /// Unlock thresholds for a career's tiers, given each tier's song count and whether it is a
        /// bonus tier. A main tier needs <paramref name="percent"/>% of the songs of the earlier main
        /// tiers completed (100 for every song); bonus tiers are open from the start.
        /// </summary>
        public static int[] GetUnlockCriteria(IReadOnlyList<(int SongCount, bool IsBonus)> tiers, int percent)
        {
            var criteria = new int[tiers.Count];
            int completedBefore = 0;
            for (int i = 0; i < tiers.Count; i++)
            {
                if (tiers[i].IsBonus)
                    continue;

                criteria[i] = (completedBefore * percent + 99) / 100;
                completedBefore += tiers[i].SongCount;
            }

            return criteria;
        }

        /// <summary>
        /// The name to show for a game folder: a sequel number is dropped when a subtitle follows it,
        /// so "Guitar Hero 4 World Tour" becomes "Guitar Hero World Tour".
        /// </summary>
        public static string GetDisplayName(string folderName)
        {
            return Regex.Replace(folderName, @"^(.+?) \d+ (?=\p{L})", "$1 ");
        }

        private static readonly Regex CoverTag = new(@"^(.+?) \((WaveGroup|Steve Ouimette)\)$", RegexOptions.IgnoreCase);

        /// <summary>
        /// Whether an artist carries the tag of the studio that recorded a game's cover version, such as
        /// "Alice Cooper (WaveGroup)". <paramref name="original"/> is the artist without that tag, or the
        /// artist unchanged when it has none.
        /// </summary>
        public static bool TryGetCoverArtist(string artist, out string original)
        {
            var match = CoverTag.Match(artist ?? string.Empty);
            original = match.Success ? match.Groups[1].Value : artist;
            return match.Success;
        }

        /// <summary>
        /// An artist line for display: covers (tagged or not master) get a small "As Made Famous By"
        /// in front of the artist, without the cover tag.
        /// </summary>
        public static string FormatArtist(string artist, bool isMaster)
        {
            return TryGetCoverArtist(artist, out var original) || !isMaster
                ? $"<size=60%>As Made Famous By</size> {original}"
                : original;
        }

        private static bool IsUnder(string path, string folder)
        {
            folder = folder.TrimEnd('\\', '/');
            return path.Length > folder.Length &&
                path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) &&
                (path[folder.Length] == '\\' || path[folder.Length] == '/');
        }
    }
}
