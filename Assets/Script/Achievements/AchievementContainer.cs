using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using YARG.BaseGames;
using YARG.Career;
using YARG.Core.Logging;
using YARG.Player;
using YARG.Scores;
using YARG.Settings;

namespace YARG.Achievements
{
    /// <summary>What the last songs did for the achievements.</summary>
    public class AchievementUpdate
    {
        /// <summary>Steps that were reached, in the order they were.</summary>
        public IReadOnlyList<(AchievementStatus Status, AchievementUnlock Unlock)> Unlocked;
        /// <summary>Achievements that came closer to their next step, closest first.</summary>
        public IReadOnlyList<AchievementStatus> Moved;
    }

    /// <summary>
    /// The achievements of the whole game: the file in the library's "_achievements" folder, everything played so far,
    /// and what that has unlocked.
    /// </summary>
    public static class AchievementContainer
    {
        private const string FILE_NAME = "achievements.json";

        private static AchievementConfig _config = new();
        private static (string Path, DateTime Written) _loadedFile;
        private static AchievementHistory _history = new();
        private static List<AchievementUnlock> _unlocks = new();

        /// <summary>Never null; empty until the song library has been scanned.</summary>
        public static AchievementOverview Overview { get; private set; } = CreateOverview();

        /// <summary>What is wrong with the file, to show on the achievements page. Empty if all is well.</summary>
        public static IReadOnlyList<string> Errors { get; private set; } = Array.Empty<string>();

        /// <summary>The "_achievements" folder of the first song folder that has one; null if none.</summary>
        public static string Folder => SettingsManager.Settings.SongFolders
            .Select(folder => Path.Combine(folder, "_achievements"))
            .FirstOrDefault(Directory.Exists);

        private static AchievementDatabase Database => ScoreContainer.Achievements;

        /// <summary>Reads everything again. Call after each scan, once songs, careers and challenges are known.</summary>
        public static void Load()
        {
            try
            {
                var stopwatch = Stopwatch.StartNew();
                var saved = Database.GetPlays();
                var earlier = EarlierPlays.Find(saved);
                Database.Insert(earlier);

                var history = new AchievementHistory
                {
                    Careers = GetCareers(),
                    Events = Database.GetEvents(),
                };
                history.AddRange(saved.Concat(earlier));
                _history = history;
                _unlocks = Database.GetUnlocks();
                Refresh();
                YargLogger.LogFormatInfo("Loaded {0} achievements and {1} plays ({2} of them new) in {3} ms",
                    _config.Achievements.Count, history.Plays.Count, earlier.Count, stopwatch.ElapsedMilliseconds);
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Failed to load achievements");
            }
        }

        /// <summary>
        /// Reads the file again if it has changed, and works out progress. New unlocks are saved, and stay among
        /// <see cref="GetUnshown"/> until <see cref="MarkAllShown"/>.
        /// </summary>
        public static void Refresh()
        {
            LoadConfig();
            _history.Challenges = ChallengeResults.GetAll();
            Overview = CreateOverview();
            Database.Insert(Overview.NewUnlocks);
            _unlocks.AddRange(Overview.NewUnlocks);
        }

        /// <summary>Works out what has changed since the last time, to show on the score screen and in the menus.</summary>
        public static AchievementUpdate Update()
        {
            var before = Overview;
            try
            {
                Refresh();
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Failed to update achievements");
            }

            var changed = Overview == before ? new List<AchievementUnlock>() : Overview.NewUnlocks;
            return new AchievementUpdate
            {
                Unlocked = changed.Select(unlock => (GetStatus(unlock), unlock)).ToList(),
                Moved = Overview == before ? new List<AchievementStatus>() : Overview.GetMoved(before).ToList(),
            };
        }

        /// <summary>Unlocks nobody has been told about, such as those from plays before achievements existed.</summary>
        public static IReadOnlyList<(AchievementStatus Status, AchievementUnlock Unlock)> GetUnshown() => _unlocks
            .Where(unlock => !unlock.Shown)
            .Select(unlock => (Status: GetStatus(unlock), Unlock: unlock))
            .Where(item => item.Status != null)
            .ToList();

        /// <summary>Marks only these as shown, for screens that don't show all of <see cref="GetUnshown"/>.</summary>
        public static void MarkShown(IEnumerable<AchievementUnlock> unlocks)
        {
            var shown = unlocks.ToList();
            foreach (var unlock in shown)
            {
                unlock.Shown = true;
            }

            Database.Update(shown);
        }

        public static void MarkAllShown()
        {
            foreach (var unlock in _unlocks)
            {
                unlock.Shown = true;
            }

            Database.MarkAllShown();
        }

        /// <summary>
        /// Saves one song: a row for each person who played it. Doesn't look at what it unlocks yet, as that is never
        /// shown during a song.
        /// </summary>
        public static void AddPlays(IReadOnlyList<AchievementPlay> plays)
        {
            Database.Insert(plays);
            foreach (var play in plays)
            {
                _history.Add(play);
            }
        }

        /// <summary>The plays that count, oldest first.</summary>
        public static IReadOnlyList<AchievementPlay> Plays => _history.Plays;

        /// <summary>Saves something that happened outside a song.</summary>
        public static void AddEvent(string name)
        {
            var item = new AchievementEvent
            {
                Name = name,
                Date = DateTime.Now,
                PlayerName = PlayerContainer.Players.FirstOrDefault(player => !player.Profile.IsBot)?.Profile.Name ?? "",
            };
            Database.Insert(new[] { item });
            _history.Events = _history.Events.Append(item).ToList();
        }

        private static AchievementStatus GetStatus(AchievementUnlock unlock) =>
            Overview.Statuses.FirstOrDefault(status => status.Achievement.Id == unlock.AchievementId);

        private static AchievementOverview CreateOverview() => AchievementOverview.Create(_config, _history, _unlocks);

        private static void LoadConfig()
        {
            string folder = Folder;
            string path = folder == null ? null : Path.Combine(folder, FILE_NAME);
            if (path == null || !File.Exists(path))
            {
                _config = new AchievementConfig();
                _loadedFile = default;
                Errors = new[] { $"There is no \"{FILE_NAME}\" in a folder called \"_achievements\" in your song folder." };
                return;
            }

            var file = (path, File.GetLastWriteTimeUtc(path));
            if (file == _loadedFile)
            {
                return;
            }

            AchievementConfig config;
            try
            {
                config = AchievementConfig.Parse(File.ReadAllText(path));
            }
            catch (IOException ex)
            {
                // Perhaps still open in an editor. Tries again next time.
                Errors = new[] { ex.Message };
                return;
            }

            _loadedFile = file;
            _config = config;
            Errors = config.Errors;
            foreach (string error in Errors)
            {
                YargLogger.LogFormatWarning("Achievements file: {0}", error);
            }
        }

        /// <summary>The careers of the official games and packs.</summary>
        private static List<CareerInfo> GetCareers()
        {
            var guitarHero = BaseGameLibrary.GetSets(SetCategory.GuitarHero);
            var rockBand = BaseGameLibrary.GetSets(SetCategory.RockBand);
            return CareerPreset.Defaults
                .Select(career => (Career: career, Set: BaseGameLibrary.GetCareerSet(career)))
                .Where(item => item.Set != null)
                .Select(item => new CareerInfo
                {
                    Id = item.Career.Id.ToString(),
                    Name = item.Set.Name,
                    DisplayName = item.Set.DisplayName,
                    Type = guitarHero.Contains(item.Set) ? "Guitar Hero" : rockBand.Contains(item.Set) ? "Rock Band" : "Custom",
                    Tiers = item.Career.Tiers.Select(tier => new CareerTierInfo
                    {
                        Id = tier.Id.ToString(),
                        Name = tier.Name,
                        IsBonus = tier.IsBonus,
                        Songs = tier.Songs.Select(song => new CareerSongInfo
                        {
                            Id = song.Id.ToString(),
                            Title = song.SongEntry?.Name,
                            Artist = song.SongEntry?.Artist,
                        }).ToList(),
                    }).ToList(),
                })
                .ToList();
        }
    }
}
