using System;
using System.Linq;
using YARG.BaseGames;
using YARG.Core;
using YARG.Core.Song;

namespace YARG.Achievements
{
    /// <summary>Copies what achievements need to know about a song.</summary>
    public static class PlayedSong
    {
        private const int HIGHEST_RATING = 6;

        /// <param name="chart">The instrument whose rating counts, as party vocals can be sung on two of them.</param>
        public static void Fill(AchievementPlay play, SongEntry song, Instrument chart)
        {
            play.Title = song.Name.Original;
            play.Artist = song.Artist.Original;
            play.Album = GetKnown(song.Album.Original, SongMetadata.DEFAULT_ALBUM);
            play.Genre = GetKnown(song.Genre.Original);
            play.Year = song.YearAsNumber == int.MaxValue ? null : song.YearAsNumber;
            play.Minutes = song.SongLengthSeconds / 60;
            play.Game = GetGame(song);

            int rating = song[chart].Intensity;
            play.Rating = rating < 0 ? null : Math.Min(rating, HIGHEST_RATING);
        }

        /// <summary>The official game a song is in, its DLC included; null for other songs.</summary>
        public static string GetGame(SongEntry song) => BaseGameLibrary.GetSets(SetCategory.GuitarHero)
            .Concat(BaseGameLibrary.GetSets(SetCategory.RockBand))
            .FirstOrDefault(game => BaseGameCatalog.IsInScope(song.ActualLocation, game, true))?.Name;

        private static string GetKnown(string value, string unknown = null) =>
            string.IsNullOrWhiteSpace(value) || value == unknown ? null : value;
    }
}
