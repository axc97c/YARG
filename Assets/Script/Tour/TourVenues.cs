using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using YARG.BaseGames;
using YARG.Core.Venue;
using YARG.Venue;

namespace YARG.Tour
{
    /// <summary>The installed venues by the names that the tour and career files use.</summary>
    public static class TourVenues
    {
        // Converted venues end in "_Band" and some others in a version, which would only clutter the files
        private static readonly Regex _suffix = new(@"(_Band|V\d+)+$");

        private static Dictionary<string, LocalGlobalVenueCandidate> _venues = new();

        /// <summary>All that a tour can use. Venues the player has turned off are left out, and Lego ones.</summary>
        public static IReadOnlyCollection<string> Names => _venues.Keys.Where(name => !BaseGameCatalog.IsLegoVenue(name)).ToList();

        public static void Load()
        {
            _venues = VenueLoader.GetGlobalLocalCandidates()
                .Where(venue => venue.Type == BackgroundType.Yarground)
                .GroupBy(venue => _suffix.Replace(Path.GetFileNameWithoutExtension(venue.FilePath), ""),
                    StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        }

        /// <returns>Null if the venue isn't installed any more.</returns>
        public static LocalGlobalVenueCandidate? Find(string name) =>
            name != null && _venues.TryGetValue(name, out var venue) ? venue : null;

        /// <summary>A name to show: "GH3_Dive" becomes "Dive", "RB3_CheapShotRecords" becomes "Cheap Shot Records".</summary>
        public static string GetDisplayName(string name) =>
            Regex.Replace(Regex.Replace(name, @"^[A-Z0-9]+_", "").Replace('_', ' '), @"(?<=[a-z])(?=[A-Z0-9])|(?<=[A-Z0-9])(?=[A-Z][a-z])", " ");
    }
}
