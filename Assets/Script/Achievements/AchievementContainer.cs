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
using YARG.Song;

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
    /// The achievements of the whole game: the file in the library's "Data/achievements" folder, everything played so far,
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

        /// <summary>The "Data/achievements" folder; null if none.</summary>
        public static string Folder => LibraryFolders.FindData("achievements");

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
                // Only the first time: screens may still be about to show these after a rescan, and mark them as shown
                if (_unlocks.Count == 0)
                {
                    _unlocks = Database.GetUnlocks();
                }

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
        /// Reads everything again after a sync. Another copy of the game has announced what it brought, so nothing of it
        /// is left to show.
        /// </summary>
        /// <returns>How many steps are new here.</returns>
        public static int LoadSynced()
        {
            var known = _unlocks.ToDictionary(unlock => unlock.Id);
            foreach (var saved in Database.GetUnlocks())
            {
                if (known.TryGetValue(saved.Id, out var unlock))
                {
                    // Screens may still be about to show this one
                    unlock.Date = saved.Date;
                    unlock.Players = saved.Players;
                    unlock.Song = saved.Song;
                    unlock.Artist = saved.Artist;
                }
                else
                {
                    _unlocks.Add(saved);
                }
            }

            int synced = _unlocks.Count - known.Count;
            var before = Overview;
            Load();
            if (Overview == before)
            {
                return synced;
            }

            // What both copies did can be enough for more steps together
            MarkShown(Overview.NewUnlocks);
            return synced + Overview.NewUnlocks.Count;
        }

        /// <summary>
        /// Reads the file again if it has changed, and works out progress. New unlocks are saved, and stay among
        /// <see cref="GetUnshown"/> until <see cref="MarkShown"/>.
        /// </summary>
        public static void Refresh()
        {
            LoadConfig();
            _history.Challenges = ChallengeResults.GetAll();
            _history.Tours = TourResults.GetAll();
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
            // A step or a whole achievement may have been removed from the file since
            .Where(item => item.Status != null && item.Unlock.Step < item.Status.Achievement.Steps.Count)
            .ToList();

        public static void MarkShown(IEnumerable<AchievementUnlock> unlocks)
        {
            var shown = unlocks.ToList();
            foreach (var unlock in shown)
            {
                unlock.Shown = true;
            }

            Database.Update(shown);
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
                Errors = new[] { $"There is no \"{FILE_NAME}\" in \"Data/achievements\" next to your song folder." };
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
            // A mistake such as a missing comma makes the whole file unreadable. Goes on with what it was before.
            if (config.Achievements.Count > 0 || config.Errors.Count == 0)
            {
                _config = config;
            }

            Errors = config.Errors;
            foreach (string error in Errors)
            {
                YargLogger.LogFormatWarning("Achievements file: {0}", error);
            }
        }

        /// <summary>The careers of the official games, our own sets and packs.</summary>
        private static List<CareerInfo> GetCareers()
        {
            var guitarHero = BaseGameLibrary.GetSets(SetCategory.GuitarHero);
            var rockBand = BaseGameLibrary.GetSets(SetCategory.RockBand);
            var other = BaseGameLibrary.GetSets(SetCategory.Other);
            var rockHero = BaseGameLibrary.GetSets(SetCategory.RockHero);
            return CareerPreset.Defaults
                .Select(career => (Career: career, Set: BaseGameLibrary.GetCareerSet(career)))
                .Where(item => item.Set != null)
                .Select(item => new CareerInfo
                {
                    Id = item.Career.Id.ToString(),
                    Name = item.Set.Name,
                    DisplayName = item.Set.DisplayName,
                    IsExtra = item.Career.IsExtra,
                    Type = guitarHero.Contains(item.Set) ? "Guitar Hero" : rockBand.Contains(item.Set) ? "Rock Band"
                        : other.Contains(item.Set) ? "Other" : rockHero.Contains(item.Set) ? "Rock Hero" : "Custom",
                    MissingSongs = BaseGameLibrary.GetMissingSongs(item.Career.Id),
                    Tiers = item.Career.Tiers.Select(tier => new CareerTierInfo
                    {
                        Id = tier.Id.ToString(),
                        Name = tier.Name,
                        IsBonus = tier.IsBonus,
                        MissingSongs = BaseGameLibrary.GetMissingSongs(tier.Id),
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
