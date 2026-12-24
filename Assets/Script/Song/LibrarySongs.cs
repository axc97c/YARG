using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core.Song;
using YARG.Settings;

namespace YARG.Song
{
    /// <summary>
    /// Finds the songs that challenge and tour files name: by their path, or by the details that identify the version when
    /// it has moved.
    /// </summary>
    public class LibrarySongs
    {
        private readonly Dictionary<string, SongEntry> _byPath = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<(string, string, string, string), SongEntry> _byVersion = new();

        public LibrarySongs(IEnumerable<SongEntry> songs)
        {
            var folders = SettingsManager.Settings.SongFolders;
            foreach (var song in songs)
            {
                string folder = folders.FirstOrDefault(folder =>
                    song.ActualLocation.StartsWith(folder, StringComparison.OrdinalIgnoreCase));
                if (folder != null)
                {
                    _byPath[song.ActualLocation[folder.Length..].Replace('\\', '/').TrimStart('/')] = song;
                }

                _byVersion.TryAdd((song.Artist.Original, song.Name.Original, song.Charter.Original, song.Source.Original), song);
            }
        }

        /// <returns>Null if the library doesn't have the song.</returns>
        public SongEntry Find(string path, string artist, string title, string charter, string source) =>
            _byPath.TryGetValue(path, out var song) || _byVersion.TryGetValue((artist, title, charter, source), out song)
                ? song
                : null;
    }
}
