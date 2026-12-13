using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace YARG.BaseGames
{
    /// <summary>
    /// One game folder under the base-games root, with its optional "&lt;name&gt; DLC" sibling folder.
    /// </summary>
    public sealed class BaseGame
    {
        public string Name { get; }
        public string Folder { get; }
        public string DlcFolder { get; }

        public BaseGame(string name, string folder, string dlcFolder)
        {
            Name = name;
            Folder = folder;
            DlcFolder = dlcFolder;
        }
    }

    /// <summary>
    /// Pure helpers for finding base games on disk and scoping songs to them (no Unity dependencies).
    /// </summary>
    public static class BaseGameCatalog
    {
        public const string DLC_SUFFIX = " DLC";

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
        /// Whether a song at <paramref name="location"/> belongs to <paramref name="game"/>; a null game
        /// means "Everything" and includes all songs.
        /// </summary>
        public static bool IsInScope(string location, BaseGame game, bool includeDlc)
        {
            if (game == null)
                return true;
            if (string.IsNullOrEmpty(location))
                return false;

            return IsUnder(location, game.Folder) ||
                includeDlc && game.DlcFolder != null && IsUnder(location, game.DlcFolder);
        }

        /// <summary>
        /// Unlock thresholds for a career's tiers, given each tier's song count and whether it is a
        /// bonus tier. A main tier needs every song of the earlier main tiers completed, as in the
        /// original games; bonus tiers are open from the start.
        /// </summary>
        public static int[] GetUnlockCriteria(IReadOnlyList<(int SongCount, bool IsBonus)> tiers)
        {
            var criteria = new int[tiers.Count];
            int completedBefore = 0;
            for (int i = 0; i < tiers.Count; i++)
            {
                if (tiers[i].IsBonus)
                    continue;

                criteria[i] = completedBefore;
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
