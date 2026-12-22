using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using YARG.Core.Logging;
using YARG.Core.Song;
using YARG.Settings;

namespace YARG.Challenges
{
    /// <summary>The challenges found in the library, matched to its songs.</summary>
    public static class ChallengeContainer
    {
        /// <summary>Every challenge, including those that haven't started, newest first.</summary>
        public static IReadOnlyList<Challenge> Challenges { get; private set; } = Array.Empty<Challenge>();

        /// <summary>The "_challenges" folder of the first song folder that has one, next to "_albums"; null if none.</summary>
        private static string ChallengeDirectory => SettingsManager.Settings.SongFolders
            .Select(folder => Path.Combine(folder, "_challenges"))
            .FirstOrDefault(Directory.Exists);

        /// <summary>Reloads every challenge file against <paramref name="songs"/>.</summary>
        public static void Load(IReadOnlyCollection<SongEntry> songs)
        {
            var challenges = new Dictionary<string, Challenge>();
            string directory = ChallengeDirectory;
            var files = directory == null ? Array.Empty<string>() : Directory.GetFiles(directory, "*.json");
            foreach (string file in files.OrderBy(file => file, StringComparer.Ordinal))
            {
                try
                {
                    var pack = JsonConvert.DeserializeObject<ChallengePack>(File.ReadAllText(file));
                    if (pack == null || pack.Format > ChallengePack.CURRENT_FORMAT)
                    {
                        YargLogger.LogFormatWarning("Skipping challenge file {0}: it needs a newer version of the game", file);
                        continue;
                    }

                    foreach (var challenge in pack.Challenges)
                    {
                        if (!challenges.TryAdd(challenge.Id, challenge))
                        {
                            YargLogger.LogFormatWarning("Skipping a second challenge with the id {0}", challenge.Id);
                        }
                    }
                }
                catch (Exception ex)
                {
                    YargLogger.LogException(ex, $"Failed to load challenge file {file}");
                }
            }

            MatchSongs(challenges.Values, songs);
            Challenges = challenges.Values
                .OrderByDescending(challenge => challenge.Start)
                .ThenBy(challenge => challenge.Kind)
                .ThenBy(challenge => challenge.Id, StringComparer.Ordinal)
                .ToList();

            int missing = Challenges.Sum(challenge => challenge.Songs.Count(song => song.Entry == null));
            YargLogger.LogFormatInfo("Loaded {0} challenges, {1} of their songs are missing", Challenges.Count, missing);
        }

        /// <summary>Links songs by their path, or by the details that identify the version when it has moved.</summary>
        private static void MatchSongs(IEnumerable<Challenge> challenges, IReadOnlyCollection<SongEntry> songs)
        {
            var byPath = new Dictionary<string, SongEntry>(StringComparer.OrdinalIgnoreCase);
            var byVersion = new Dictionary<(string, string, string, string), SongEntry>();
            var folders = SettingsManager.Settings.SongFolders;
            foreach (var song in songs)
            {
                string folder = folders.FirstOrDefault(folder =>
                    song.ActualLocation.StartsWith(folder, StringComparison.OrdinalIgnoreCase));
                if (folder != null)
                {
                    byPath[song.ActualLocation[folder.Length..].Replace('\\', '/').TrimStart('/')] = song;
                }

                byVersion.TryAdd((song.Artist.Original, song.Name.Original, song.Charter.Original, song.Source.Original), song);
            }

            foreach (var song in challenges.SelectMany(challenge => challenge.Songs))
            {
                if (byPath.TryGetValue(song.Path, out var entry) ||
                    byVersion.TryGetValue((song.Artist, song.Title, song.Charter, song.Source), out entry))
                {
                    song.Entry = entry;
                }
            }
        }
    }
}
