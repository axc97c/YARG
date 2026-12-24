using System;
using System.Collections.Generic;
using YARG.Core;

namespace YARG.Achievements
{
    /// <summary>
    /// What achievements remember about one person playing one song: a row in the score database, whose columns are the
    /// properties. Percentages are 0-100. A value is null when it isn't known, which is so for most details of plays
    /// from before achievements existed, or when it doesn't apply; a filter on it then never matches.
    /// </summary>
    public class AchievementPlay
    {
        public int Id { get; set; }

        /// <summary>The same for everyone who played the song together.</summary>
        public string SessionId { get; set; }
        /// <summary>The saved score this belongs to; 0 for failed songs and songs in Tour, which save none.</summary>
        public int GameRecordId { get; set; }
        /// <summary>When the song ended. The same for the whole session.</summary>
        public DateTime Date { get; set; }
        /// <summary>
        /// False for a saved score that achievements ignore, such as one with No Fail. It is kept so that it isn't
        /// taken for an earlier play that still has to be added.
        /// </summary>
        public bool Counts { get; set; }
        /// <summary>The song was failed instead of finished.</summary>
        public bool Failed { get; set; }
        /// <summary>Played in Tour, where perks change points and star power. Those are left null.</summary>
        public bool InTour { get; set; }

        public Guid   PlayerId   { get; set; }
        public string PlayerName { get; set; }

        // The song. Kept here so progress survives songs that are removed.
        public string  Title   { get; set; }
        public string  Artist  { get; set; }
        public string  Album   { get; set; }
        public string  Genre   { get; set; }
        public int?    Year    { get; set; }
        public double? Minutes { get; set; }
        /// <summary>The folder name of the official game, without " DLC"; null for other songs.</summary>
        public string  Game    { get; set; }
        /// <summary>How hard the song is rated for <see cref="Instrument"/>, 0-6.</summary>
        public int?    Rating  { get; set; }

        /// <summary>The name of the installed venue it was played in; null for other backgrounds.</summary>
        public string Venue { get; set; }

        // Set when it was played in a career
        public string CareerId     { get; set; }
        public string CareerTierId { get; set; }
        public string CareerSongId { get; set; }

        /// <summary>The album this song finished, when all of it was played in order in Album Mode.</summary>
        public string FinishedAlbum { get; set; }
        /// <summary>Length of the setlist this song finished, if nothing in it was failed or paused.</summary>
        public double? SetlistMinutes { get; set; }

        public Instrument Instrument { get; set; }
        public Difficulty Difficulty { get; set; }

        /// <summary>0-6, where 6 is gold.</summary>
        public int?    Stars     { get; set; }
        public double? Accuracy  { get; set; }
        /// <summary>100 is normal speed.</summary>
        public double? Speed     { get; set; }
        public int?    Score     { get; set; }
        public bool?   FullCombo { get; set; }
        public int?    Streak    { get; set; }
        /// <summary>How much of the song was over when it was failed.</summary>
        public double? Progress  { get; set; }
        /// <summary>The crowd meter at the end.</summary>
        public double? Meter     { get; set; }

        public int?    StarPowerUses    { get; set; }
        /// <summary>The longest time star power kept running.</summary>
        public double? StarPowerSeconds { get; set; }
        /// <summary>How full the star power bar was at the end.</summary>
        public double? StarPowerLeft    { get; set; }

        /// <summary>The lowest result of all solos in the song.</summary>
        public double? WorstSolo   { get; set; }
        /// <summary>Notes in the longest solo of which every note was hit.</summary>
        public int?    PerfectSolo { get; set; }
        /// <summary>Hammer-ons and pull-offs hit.</summary>
        public int?    HammerOns         { get; set; }
        public int?    HammerOnsStrummed { get; set; }
        /// <summary>Share of the strums that went up.</summary>
        public double? UpStrums { get; set; }

        /// <summary>Share of the kick notes hit.</summary>
        public double? Kicks    { get; set; }
        /// <summary>Times star power was started with a drum fill.</summary>
        public int?    FillUses { get; set; }

        /// <summary>Share of the vocal phrases with the top rating.</summary>
        public double? TopPhrases { get; set; }
        /// <summary>Percussion sections of which every note was hit.</summary>
        public int?    PerfectPercussion { get; set; }

        public bool? LeftyFlip { get; set; }
        /// <summary>A guitar part played with a gamepad or keyboard.</summary>
        public bool? WrongController { get; set; }

        /// <summary>People in the session, without bots.</summary>
        public int? Players   { get; set; }
        public int? BandStars { get; set; }
        /// <summary>Times this player brought a failed player back.</summary>
        public int? Revives   { get; set; }
        /// <summary>Unison bonuses of the band. Only on the session's first row, so totals don't count them twice.</summary>
        public int? Unisons   { get; set; }
        /// <summary>The number of players if all of them had star power running at once, otherwise 0.</summary>
        public int? BandStarPower { get; set; }
        /// <summary>The longest streak everyone was on at the same time.</summary>
        public int? BandStreak    { get; set; }
        /// <summary>The smallest difference in accuracy with a player who got at least as many stars.</summary>
        public double? AccuracyGap { get; set; }

        // Worked out from the plays before this one by AchievementHistory, so these are fields and not saved

        /// <summary>The player's last try at this song was failed.</summary>
        public bool AfterFail;
        /// <summary>Higher than the player's earlier best score on this song and instrument.</summary>
        public bool BeatBest;

        /// <summary>The values that config files can use in "min", "max" and "stat", by name.</summary>
        public static readonly IReadOnlyDictionary<string, Func<AchievementPlay, double?>> Stats =
            new Dictionary<string, Func<AchievementPlay, double?>>
            {
                ["stars"] = play => play.Stars,
                ["accuracy"] = play => play.Accuracy,
                ["speed"] = play => play.Speed,
                ["score"] = play => play.Score,
                ["fullCombo"] = play => ToNumber(play.FullCombo),
                ["streak"] = play => play.Streak,
                ["progress"] = play => play.Progress,
                ["meter"] = play => play.Meter,
                ["minutes"] = play => play.Minutes,
                ["year"] = play => play.Year,
                ["rating"] = play => play.Rating,
                ["setlistMinutes"] = play => play.SetlistMinutes,
                ["starPowerUses"] = play => play.StarPowerUses,
                ["starPowerSeconds"] = play => play.StarPowerSeconds,
                ["starPowerLeft"] = play => play.StarPowerLeft,
                ["worstSolo"] = play => play.WorstSolo,
                ["perfectSolo"] = play => play.PerfectSolo,
                ["hammerOns"] = play => play.HammerOns,
                ["hammerOnsStrummed"] = play => play.HammerOnsStrummed,
                ["upStrums"] = play => play.UpStrums,
                ["kicks"] = play => play.Kicks,
                ["fillUses"] = play => play.FillUses,
                ["topPhrases"] = play => play.TopPhrases,
                ["perfectPercussion"] = play => play.PerfectPercussion,
                ["leftyFlip"] = play => ToNumber(play.LeftyFlip),
                ["wrongController"] = play => ToNumber(play.WrongController),
                ["players"] = play => play.Players,
                ["bandStars"] = play => play.BandStars,
                ["revives"] = play => play.Revives,
                ["unisons"] = play => play.Unisons,
                ["bandStarPower"] = play => play.BandStarPower,
                ["bandStreak"] = play => play.BandStreak,
                ["accuracyGap"] = play => play.AccuracyGap,
                ["afterFail"] = play => ToNumber(play.AfterFail),
                ["beatBest"] = play => ToNumber(play.BeatBest),
            };

        private static double? ToNumber(bool? value) => value == null ? (double?) null : value.Value ? 1 : 0;
    }
}
