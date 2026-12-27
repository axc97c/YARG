using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using YARG.Core;
using YARG.Core.Logging;
using YARG.Core.Song;
using YARG.Core.Utility;
using YARG.Helpers;
using YARG.Settings;
using YARG.Song;

namespace YARG.Playlists
{
    /// <summary>
    /// Loads album definitions (one JSON file per album in the "albums" data folder) and resolves their tracks
    /// against the song library by artist, title and album tag. Only albums that pass <see cref="IsListable"/> are kept.
    /// Rebuilt whenever the song containers are refilled, so new files are picked up by a rescan.
    /// </summary>
    public static class AlbumContainer
    {
        private const int    MINIMUM_TRACKS_FOUND          = 5;
        private const double MINIMUM_COMPLETENESS          = 0.8;
        private const int    MINIMUM_TRACKS_UNKNOWN_TOTAL = 8;

        private const string OFFICIAL_FOLDER          = "1 Official";
        private const string ROCK_BAND_NETWORK_FOLDER = "Rock Band Network";
        private const string AUTOCHART_FOLDER         = "3 AutoChart";

        private static readonly Regex RemasterSuffix =
            new(@"\s*\([^()]*\bremaster(ed)?\b[^()]*\)\s*$", RegexOptions.IgnoreCase);

        /// <summary>
        /// Whether an album with <paramref name="found"/> real tracks out of <paramref name="total"/> (null when
        /// unknown) counts as an album: at least 80% and 5 tracks when the total is known, else 8 tracks.
        /// </summary>
        public static bool IsListable(int found, int? total)
        {
            return total == null
                ? found >= MINIMUM_TRACKS_UNKNOWN_TOTAL
                : found >= MINIMUM_TRACKS_FOUND && found >= total.Value * MINIMUM_COMPLETENESS;
        }

        private class AlbumFile
        {
            public string           Artist;
            public string           Album;
            public string           Year;
            /// <summary>Official track count, or null when unknown (the name then shows "(found/??)").</summary>
            public int?             TotalTracks;
            /// <summary>Optional library sub-path, preferred between sources that are otherwise equal.</summary>
            public string           Folder;
            public List<AlbumTrack> Tracks;
        }

        private class AlbumTrack
        {
            public int    Number;
            public string Title;
            public string Artist;
            /// <summary>Full-album or medley chart: played after the album, never counted towards completeness.</summary>
            public bool   Extra;
        }

        public class Album
        {
            /// <summary>"Artist - Album (Year)", plus " (X/Y)" when tracks are missing.</summary>
            public string      Name;
            public string      Artist;
            public string      Title;
            public SongEntry[] Songs;
            public Playlist    Playlist;
            /// <summary>Official track count (never below the real tracks in the file), or null when unknown.</summary>
            public int?        TotalTracks;

            // Keyed by hash: playlist views show the first chart with a hash, which may not be the one picked here.
            private readonly Dictionary<HashWrapper, int> _trackNumbers = new();
            private readonly HashSet<HashWrapper>         _realTrackHashes = new();

            public Album(List<(int Number, SongEntry Song, bool Extra)> tracks)
            {
                Songs = tracks.Select(t => t.Song).ToArray();
                foreach (var (number, song, extra) in tracks)
                {
                    _trackNumbers.TryAdd(song.Hash, number);
                    if (!extra)
                    {
                        _realTrackHashes.Add(song.Hash);
                    }
                }
            }

            public int GetTrackNumber(SongEntry song) =>
                _trackNumbers.TryGetValue(song.Hash, out int number) ? number : 0;

            /// <summary>Whether the album still passes <see cref="IsListable"/> with only <paramref name="songs"/>.</summary>
            public bool IsListableWith(IEnumerable<SongEntry> songs)
            {
                int found = songs.Select(s => s.Hash).Distinct().Count(_realTrackHashes.Contains);
                return IsListable(found, TotalTracks);
            }
        }

        private static List<Album>               _albums = new();
        private static Dictionary<string, Album> _albumsByName = new();

        public static IReadOnlyList<Album> Albums => _albums;

        /// <summary>The "Data/albums" folder next to the songs; null if none.</summary>
        public static string AlbumDirectory => LibraryFolders.FindData("albums");

        public static bool TryGetAlbum(string name, out Album album) => _albumsByName.TryGetValue(name, out album);

        public static bool TryGetAlbum(Playlist playlist, out Album album)
        {
            // By id, not reference: a playlist saved across a menu reload may predate the latest rescan.
            album = playlist == null ? null : _albums.FirstOrDefault(a => a.Playlist.Id == playlist.Id);
            return album != null;
        }

        /// <summary>
        /// Reloads every album file against <paramref name="songs"/> and returns one category per album,
        /// ordered by artist then album title, for the Album Mode sort.
        /// </summary>
        public static SongCategory[] Load(SongEntry[] songs)
        {
            var directory = AlbumDirectory;
            string GetLibraryPath(SongEntry song) =>
                AlbumContainer.GetLibraryPath(song.ActualLocation, SettingsManager.Settings.SongFolders);

            var songsByKey = new Dictionary<string, List<SongEntry>>();
            foreach (var song in songs)
            {
                string key = MakeKey(song.Artist.Original, GetMatchTitle(GetLibraryPath(song), song.Name.Original),
                    song.Album.Original);
                if (!songsByKey.TryGetValue(key, out var list))
                {
                    songsByKey.Add(key, list = new List<SongEntry>());
                }
                list.Add(song);
            }

            var albums = new List<Album>();
            var files = directory != null ? Directory.GetFiles(directory, "*.json") : Array.Empty<string>();
            foreach (string path in files)
            {
                AlbumFile file;
                try
                {
                    file = JsonConvert.DeserializeObject<AlbumFile>(File.ReadAllText(path));
                }
                catch (Exception ex)
                {
                    YargLogger.LogException(ex, $"Failed to load album file {path}");
                    continue;
                }

                var album = Resolve(file, songsByKey, GetLibraryPath);
                if (album != null)
                {
                    albums.Add(album);
                }
            }

            albums.Sort((a, b) =>
            {
                int result = CompareText(a.Artist, b.Artist);
                return result != 0 ? result : CompareText(a.Title, b.Title);
            });

            _albums = albums;
            _albumsByName = new Dictionary<string, Album>();
            foreach (var album in albums)
            {
                _albumsByName.TryAdd(album.Name, album);
            }

            return albums.Select(a => new SongCategory(a.Name, a.Songs, GetCategoryGroup(a.Artist))).ToArray();
        }

        /// <returns>The path of a song from its song folder, such as "1 Official/…"; unchanged if it is in none of them.</returns>
        public static string GetLibraryPath(string location, IEnumerable<string> songFolders) => songFolders
            .Where(folder => !string.IsNullOrWhiteSpace(folder))
            .Select(folder => Path.GetRelativePath(folder, location).Replace('\\', '/'))
            .FirstOrDefault(path => !path.StartsWith("../") && !Path.IsPathRooted(path)) ?? location;

        private static Album Resolve(AlbumFile file, Dictionary<string, List<SongEntry>> songsByKey,
            Func<SongEntry, string> getLibraryPath)
        {
            if (file?.Tracks == null || string.IsNullOrWhiteSpace(file.Artist) || string.IsNullOrWhiteSpace(file.Album))
            {
                return null;
            }

            var found = new List<(AlbumTrack Track, List<SongEntry> Matches)>();
            int realTracks = 0;
            int realTracksFound = 0;
            foreach (var track in file.Tracks.OrderBy(t => t.Number))
            {
                if (!track.Extra)
                {
                    realTracks++;
                }

                if (!songsByKey.TryGetValue(MakeKey(track.Artist ?? file.Artist, track.Title, file.Album),
                        out var matches))
                {
                    continue;
                }

                found.Add((track, matches));
                if (!track.Extra)
                {
                    realTracksFound++;
                }
            }

            // The file can list more real tracks than its stated total, so never count fewer than that
            int? total = file.TotalTracks == null ? null : Math.Max(file.TotalTracks.Value, realTracks);
            if (!IsListable(realTracksFound, total))
            {
                YargLogger.LogFormatDebug("Skipping album {0}: only {1} tracks found", $"{file.Artist} - {file.Album}",
                    realTracksFound);
                return null;
            }

            string name = $"{file.Artist} - {file.Album}";
            if (!string.IsNullOrWhiteSpace(file.Year))
            {
                name += $" ({file.Year})";
            }
            if (total == null)
            {
                name += $" ({realTracksFound}/??)";
            }
            else if (realTracksFound < total)
            {
                name += $" ({realTracksFound}/{total})";
            }

            var charts = found.Select(f => f.Matches
                .Select(s => (getLibraryPath(s), CountGuitarDifficulties(s), s.IsDuplicate)).ToArray()).ToList();
            var picks = PickCharts(charts, found.Select(f => f.Track.Extra).ToArray(), file.Folder);
            var tracks = found.Select((f, i) => (f.Track.Number, f.Matches[picks[i]], f.Track.Extra)).ToList();

            var album = new Album(tracks)
            {
                Name = name,
                Artist = file.Artist,
                Title = file.Album,
                TotalTracks = total,
            };
            album.Playlist = new Playlist
            {
                Name = name,
                Author = file.Artist,
                Id = CreateStableId(name),
                SongHashes = album.Songs.Select(s => s.Hash).ToList(),
                ReadOnly = true,
            };
            return album;
        }

        /// <summary>
        /// Picks the chart for each track of an album, as indexes into <paramref name="tracks"/>, keeping to as few
        /// sources (see <see cref="GetSource"/>) as possible. A source with every real track supplies them all, unless
        /// the official games have every track between them. Otherwise tracks come from official games first, then
        /// from packs, charters and albums, then from autocharts, and within those from the source with the most tracks.
        /// </summary>
        /// <param name="tracks">The charts found for each track, with paths relative to the library.</param>
        /// <param name="extras">Which tracks are extras, which don't count towards having every track.</param>
        /// <param name="folder">The album's own library folder, or null.</param>
        public static int[] PickCharts(IReadOnlyList<(string Path, int Difficulties, bool IsDuplicate)[]> tracks,
            bool[] extras, string folder)
        {
            string normalizedFolder = folder?.Replace('\\', '/');
            int realTracks = extras.Count(extra => !extra);

            var charts = tracks.SelectMany((matches, track) => matches.Select((chart, index) =>
                (Track: track, Index: index, Chart: chart, Source: GetSource(chart.Path)))).ToList();
            var sources = charts
                .GroupBy(c => c.Source)
                .Select(source => (
                    Name: source.Key,
                    Rank: GetSourceRank(source.Key),
                    Tracks: source.Where(c => !extras[c.Track]).Select(c => c.Track).Distinct().Count(),
                    Difficulties: source.GroupBy(c => c.Track).Sum(t => t.Max(c => c.Chart.Difficulties)),
                    IsAlbumFolder: !string.IsNullOrEmpty(normalizedFolder) && source.Any(c =>
                        c.Chart.Path.Contains(normalizedFolder, StringComparison.OrdinalIgnoreCase))))
                .OrderBy(s => s.Rank)
                .ThenByDescending(s => s.Tracks)
                .ThenByDescending(s => s.Difficulties)
                .ThenByDescending(s => s.IsAlbumFolder)
                .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            int officialTracks = charts.Where(c => !extras[c.Track] && GetSourceRank(c.Source) == 0)
                .Select(c => c.Track).Distinct().Count();
            int complete = sources.FindIndex(s => s.Tracks == realTracks);
            if (officialTracks < realTracks && complete > 0)
            {
                var source = sources[complete];
                sources.RemoveAt(complete);
                sources.Insert(0, source);
            }

            var order = sources.Select(s => s.Name).ToList();
            return charts
                .GroupBy(c => c.Track)
                .OrderBy(track => track.Key)
                .Select(track => track
                    .OrderBy(c => order.IndexOf(c.Source))
                    .ThenByDescending(c => c.Chart.Difficulties)
                    .ThenBy(c => c.Chart.IsDuplicate)
                    .First().Index)
                .ToArray();
        }

        /// <summary>
        /// The source a chart belongs to: its game, pack, charter or album folder. Everything autocharted is one source.
        /// </summary>
        private static string GetSource(string path)
        {
            var folders = path.Split('/');
            int depth = folders[0] switch
            {
                OFFICIAL_FOLDER  => 3,
                AUTOCHART_FOLDER => 1,
                _                => 2,
            };
            return string.Join('/', folders.Take(depth));
        }

        // Rock Band Network songs were made by the community, so they rank with the packs wherever their folder is.
        private static int GetSourceRank(string source)
        {
            if (source == AUTOCHART_FOLDER)
            {
                return 2;
            }

            return source.StartsWith(OFFICIAL_FOLDER + "/") && !source.EndsWith("/" + ROCK_BAND_NETWORK_FOLDER) ? 0 : 1;
        }

        /// <summary>
        /// The title a chart is matched by. Autocharts keep the title of the audio they were made from, such as
        /// "Would? (2022 Remaster)", while albums list the plain one.
        /// </summary>
        public static string GetMatchTitle(string path, string title)
        {
            return path.StartsWith(AUTOCHART_FOLDER + "/") ? RemasterSuffix.Replace(title, string.Empty) : title;
        }

        private static int CountGuitarDifficulties(SongEntry song)
        {
            int mask = (int) song[Instrument.FiveFretGuitar].Difficulties;
            int count = 0;
            for (; mask != 0; mask &= mask - 1)
            {
                count++;
            }
            return count;
        }

        /// <summary>
        /// What a chart and an album's track are matched by. The album is part of it because the same title on another
        /// album is often another recording, such as a live one.
        /// </summary>
        public static string MakeKey(string artist, string title, string album)
        {
            return Normalize(artist) + "\n" + Normalize(title) + "\n" + Normalize(album);
        }

        private static string Normalize(string text)
        {
            text = RichTextUtils.StripRichTextTags(text ?? string.Empty);
            return string.Join(' ', text.Split((char[]) null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
        }

        private static int CompareText(string a, string b)
        {
            return string.Compare(RichTextUtils.StripRichTextTags(a), RichTextUtils.StripRichTextTags(b),
                StringComparison.OrdinalIgnoreCase);
        }

        // Matches the shortcut grouping used by the other artist-based sorts.
        private static string GetCategoryGroup(string artist)
        {
            artist = RichTextUtils.StripRichTextTags(artist).Trim();
            if (artist.Length == 0 || !char.IsLetterOrDigit(artist[0]))
            {
                return "*";
            }

            return char.IsDigit(artist[0]) ? "0-9" : char.ToUpperInvariant(artist[0]).ToString();
        }

        private static Guid CreateStableId(string name)
        {
            using var md5 = MD5.Create();
            return new Guid(md5.ComputeHash(Encoding.UTF8.GetBytes(name)));
        }
    }
}
