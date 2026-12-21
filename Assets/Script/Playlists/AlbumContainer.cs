using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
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
    /// against the song library by artist + title. Only albums that pass <see cref="IsListable"/> are kept.
    /// Rebuilt whenever the song containers are refilled, so new files are picked up by a rescan.
    /// </summary>
    public static class AlbumContainer
    {
        private const int    MINIMUM_TRACKS_FOUND          = 5;
        private const double MINIMUM_COMPLETENESS          = 0.8;
        private const int    MINIMUM_TRACKS_UNKNOWN_TOTAL = 8;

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
            /// <summary>Optional library sub-path; when a track matches several charts, ones under it win.</summary>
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

        /// <summary>The "_albums" folder of the first song folder that has one, so albums live with the songs; null if none.</summary>
        public static string AlbumDirectory => SettingsManager.Settings.SongFolders
            .Select(folder => Path.Combine(folder, "_albums"))
            .FirstOrDefault(Directory.Exists);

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
            var songsByKey = new Dictionary<string, List<SongEntry>>();
            foreach (var song in songs)
            {
                string key = MakeKey(song.Artist.Original, song.Name.Original);
                if (!songsByKey.TryGetValue(key, out var list))
                {
                    songsByKey.Add(key, list = new List<SongEntry>());
                }
                list.Add(song);
            }

            var albums = new List<Album>();
            var directory = AlbumDirectory;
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

                var album = Resolve(file, songsByKey);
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

        private static Album Resolve(AlbumFile file, Dictionary<string, List<SongEntry>> songsByKey)
        {
            if (file?.Tracks == null || string.IsNullOrWhiteSpace(file.Artist) || string.IsNullOrWhiteSpace(file.Album))
            {
                return null;
            }

            var tracks = new List<(int, SongEntry, bool)>();
            int realTracks = 0;
            int realTracksFound = 0;
            foreach (var track in file.Tracks.OrderBy(t => t.Number))
            {
                if (!track.Extra)
                {
                    realTracks++;
                }

                if (!songsByKey.TryGetValue(MakeKey(track.Artist ?? file.Artist, track.Title), out var matches))
                {
                    continue;
                }

                tracks.Add((track.Number, PickSong(matches, file.Folder), track.Extra));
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

        // Prefer the chart with the most guitar difficulties (an official chart over an Expert-only custom, so
        // sets limited to easier charts keep the album), then one from the album's own folder, then one that
        // isn't a duplicate (duplicates are hidden).
        private static SongEntry PickSong(List<SongEntry> matches, string folder)
        {
            string normalizedFolder = folder?.Replace('\\', '/');
            return matches
                .OrderByDescending(CountGuitarDifficulties)
                .ThenByDescending(s => !string.IsNullOrEmpty(normalizedFolder) && s.ActualLocation.Replace('\\', '/')
                    .Contains(normalizedFolder, StringComparison.OrdinalIgnoreCase))
                .ThenBy(s => s.IsDuplicate)
                .First();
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

        private static string MakeKey(string artist, string title)
        {
            return Normalize(artist) + "\n" + Normalize(title);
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
