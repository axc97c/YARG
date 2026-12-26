using System.IO;
using System.Linq;
using RockHero.Sync;
using YARG.Settings;
using YARG.Settings.Customization;

namespace YARG.Song
{
    /// <summary>What belongs to the song library but isn't songs, in Content and Data next to a song folder.</summary>
    public static class LibraryFolders
    {
        /// <summary>"Content/characters"; without one, the folder with the player's other custom content. That one may not exist.</summary>
        public static string Characters => FindContent("characters")
            ?? Path.Combine(CustomContentManager.CustomizationDirectory, "characters");

        /// <returns>For example Content/venues next to the first song folder that has one; null if none.</returns>
        public static string FindContent(string name) => Find("content", name);

        /// <returns>For example Data/albums next to the first song folder that has one; null if none.</returns>
        public static string FindData(string name) => Find("data", name);

        private static string Find(string root, string name) => SettingsManager.Settings.SongFolders
            .Where(folder => !string.IsNullOrWhiteSpace(folder))
            .Select(folder => Path.Combine(CopyFolders.ContentRoots(folder)[root], name))
            .FirstOrDefault(Directory.Exists);
    }
}
