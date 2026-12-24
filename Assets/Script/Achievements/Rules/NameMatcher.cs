using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace YARG.Achievements
{
    /// <summary>
    /// Compares names from config files with names in songs, whose spelling differs from game to game. A config entry
    /// can hold several names with "|" between them; the first is the one to show.
    /// </summary>
    public static class NameMatcher
    {
        // The studios that recorded cover versions, which some songs have after the artist's name
        private static readonly Regex CoverTag = new(@" \((WaveGroup|Steve Ouimette)\)$", RegexOptions.IgnoreCase);

        // The same few thousand names are compared again after every song
        private static readonly ConcurrentDictionary<string, string> Normalized = new();

        /// <summary>The name without case, accents, punctuation, "The" in front and tags for covers.</summary>
        public static string Normalize(string name)
        {
            return string.IsNullOrEmpty(name) ? "" : Normalized.GetOrAdd(name, CreateNormalized);
        }

        private static string CreateNormalized(string name)
        {
            string text = CoverTag.Replace(name.Trim(), "").Replace("&", " and ").Normalize(NormalizationForm.FormD);
            var letters = new StringBuilder(text.Length);
            foreach (char c in text)
            {
                if (char.IsLetterOrDigit(c))
                {
                    letters.Append(char.ToLowerInvariant(c));
                }
                else if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && c != '\'' && c != '’' &&
                    c != '.' && letters.Length > 0 && letters[^1] != ' ')
                {
                    letters.Append(' ');
                }
            }

            string result = letters.ToString().Trim();
            if (result.Length == 0)
            {
                // Names of only punctuation, such as "!!!"
                return name.Trim();
            }

            return result.StartsWith("the ", StringComparison.Ordinal) ? result[4..] : result;
        }

        /// <summary>The same for every version of a song, whichever game it is from.</summary>
        public static string GetSongKey(string artist, string title) => $"{Normalize(artist)}\n{Normalize(title)}";

        /// <summary>The name of a config entry to show.</summary>
        public static string GetDisplayName(string entry) => entry.Split('|')[0].Trim();
    }

    /// <summary>A list of names from a config file.</summary>
    public class NameList
    {
        private readonly Dictionary<string, string> _entries = new();

        /// <summary>The names to show, in the order of the file.</summary>
        public IReadOnlyList<string> DisplayNames { get; }

        public NameList(IEnumerable<string> entries)
        {
            var names = new List<string>();
            foreach (string entry in entries)
            {
                string displayName = NameMatcher.GetDisplayName(entry);
                names.Add(displayName);
                foreach (string part in entry.Split('|'))
                {
                    _entries.TryAdd(NameMatcher.Normalize(part), displayName);
                }
            }

            DisplayNames = names;
        }

        /// <summary>The entry that <paramref name="name"/> fits, by the name to show; null if none does.</summary>
        public string Find(string name) => _entries.TryGetValue(NameMatcher.Normalize(name), out string entry) ? entry : null;
    }
}
