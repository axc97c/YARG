using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using YARG.Core.Logging;
using YARG.Core.Song;
using YARG.Core.Utility;
using YARG.Helpers;
using YARG.Song;

namespace YARG.Playlists
{
    /// <summary>
    /// Loads album definitions (one JSON file per album in the "albums" data folder) and resolves their tracks
    /// against the song library by artist + title. Albums with fewer than 5 of their real tracks present are
    /// skipped. Rebuilt whenever the song containers are refilled, so new files are picked up by a rescan.
    /// </summary>
    public static class AlbumContainer
    {
        private const int MINIMUM_TRACKS_FOUND = 5;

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

            // Keyed by hash: playlist views show the first chart with a hash, which may not be the one picked here.
            private readonly Dictionary<HashWrapper, int> _trackNumbers = new();

            public Album(List<(int Number, SongEntry Song)> tracks)
            {
                Songs = tracks.Select(t => t.Song).ToArray();
                foreach (var (number, song) in tracks)
                {
                    _trackNumbers.TryAdd(song.Hash, number);
                }
            }

            public int GetTrackNumber(SongEntry song) =>
                _trackNumbers.TryGetValue(song.Hash, out int number) ? number : 0;
        }

        private static List<Album>               _albums = new();
        private static Dictionary<string, Album> _albumsByName = new();

        public static IReadOnlyList<Album> Albums => _albums;

        public static string AlbumDirectory => Path.Combine(PathHelper.PersistentDataPath, "albums");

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
            Directory.CreateDirectory(AlbumDirectory);
            foreach (string path in Directory.GetFiles(AlbumDirectory, "*.json"))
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

            var tracks = new List<(int, SongEntry)>();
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

                tracks.Add((track.Number, PickSong(matches, file.Folder)));
                if (!track.Extra)
                {
                    realTracksFound++;
                }
            }

            if (realTracksFound < MINIMUM_TRACKS_FOUND)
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
            if (file.TotalTracks == null)
            {
                name += $" ({realTracksFound}/??)";
            }
            else if (realTracksFound < Math.Max(file.TotalTracks.Value, realTracks))
            {
                // The file can list more real tracks than its stated total, so never show fewer than that
                name += $" ({realTracksFound}/{Math.Max(file.TotalTracks.Value, realTracks)})";
            }

            var album = new Album(tracks)
            {
                Name = name,
                Artist = file.Artist,
                Title = file.Album,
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

        // Prefer a chart from the album's own folder, then one that isn't a duplicate (duplicates are hidden).
        private static SongEntry PickSong(List<SongEntry> matches, string folder)
        {
            if (!string.IsNullOrEmpty(folder))
            {
                string normalizedFolder = folder.Replace('\\', '/');
                foreach (var song in matches)
                {
                    if (song.ActualLocation.Replace('\\', '/').Contains(normalizedFolder, StringComparison.OrdinalIgnoreCase))
                    {
                        return song;
                    }
                }
            }

            return matches.FirstOrDefault(s => !s.IsDuplicate) ?? matches[0];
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
