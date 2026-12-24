using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using YARG.Core;
using YARG.Core.Game;
using YARG.Core.Replays;
using YARG.Core.Song;
using YARG.Scores;
using YARG.Song;

namespace YARG.Achievements
{
    /// <summary>Turns saved scores that achievements don't know yet into plays, such as those from before they existed.</summary>
    public static class EarlierPlays
    {
        /// <param name="known">The plays that are saved already.</param>
        public static List<AchievementPlay> Find(IReadOnlyList<AchievementPlay> known)
        {
            var knownIds = known.Select(play => play.GameRecordId).ToHashSet();
            var records = ScoreContainer.GetAllGameRecords().Where(record => !knownIds.Contains(record.Id)).ToList();
            var plays = new List<AchievementPlay>();
            if (records.Count == 0)
            {
                return plays;
            }

            // Scores of replays that were played along with belong to nobody
            var scores = ScoreContainer.GetAllPlayerScoreRecords().Where(score => !score.IsReplay)
                .ToLookup(score => score.GameRecordId);
            var names = ScoreContainer.GetPlayerNames();
            var completions = ScoreContainer.Careers.GetAllSongCompletions().ToLookup(completion => completion.GameRecordId);

            // Reading the replays takes nearly all of the time
            var noFail = records.AsParallel().Where(HadNoFail).Select(record => record.Id).ToHashSet();

            foreach (var record in records.OrderBy(record => record.Date).ThenBy(record => record.Id))
            {
                var people = scores[record.Id].ToList();
                if (people.Count == 0)
                {
                    continue;
                }

                var song = GetSong(record);
                var career = completions[record.Id].FirstOrDefault();
                string session = Guid.NewGuid().ToString();
                bool counts = !record.PlayedWithReplay && record.SongSpeed >= 1 && !noFail.Contains(record.Id);

                var band = people.Select(score => new AchievementPlay
                {
                    SessionId = session,
                    GameRecordId = record.Id,
                    Date = record.Date,
                    Counts = counts,
                    PlayerId = score.PlayerId,
                    PlayerName = names.GetValueOrDefault(score.PlayerId, ""),
                    CareerId = career?.CareerId.ToString(),
                    CareerTierId = career?.TierId.ToString(),
                    CareerSongId = career?.CareerSongId.ToString(),
                    Instrument = score.Instrument,
                    Difficulty = score.Difficulty,
                    Stars = GetStars(score.Stars),
                    Accuracy = score.GetPercent() * 100,
                    Speed = Math.Round(record.SongSpeed * 100, 1),
                    Score = score.Score,
                    FullCombo = score.IsFc,
                    Players = people.Count,
                    BandStars = GetStars(record.BandStars),
                }).ToList();

                for (int i = 0; i < band.Count; i++)
                {
                    if (song == null)
                    {
                        band[i].Title = record.SongName;
                        band[i].Artist = record.SongArtist;
                    }
                    else
                    {
                        PlayedSong.Fill(band[i], song, people[i].VocalChartSource ?? band[i].Instrument);
                    }

                    band[i].AccuracyGap = SongDetails.GetAccuracyGap(band, band[i]);
                }

                plays.AddRange(band);
            }

            return plays;
        }

        private static int GetStars(StarAmount stars) => Math.Max((int) stars, 0);

        /// <summary>The song in the library, from an official game if it is there more than once.</summary>
        private static SongEntry GetSong(GameRecord record)
        {
            return SongContainer.SongsByHash.TryGetValue(HashWrapper.Create(record.SongChecksum), out var songs)
                ? songs.Find(song => PlayedSong.GetGame(song) != null) ?? songs[0]
                : null;
        }

        /// <summary>Only the replay says so. Without one the score gets the benefit of the doubt.</summary>
        private static bool HadNoFail(GameRecord record)
        {
            if (record.ReplayFileName == null)
            {
                return false;
            }

            string path = Path.Combine(ScoreContainer.ScoreReplayDirectory, record.ReplayFileName + ".replay");
            return File.Exists(path) && ReplayIO.TryDeserialize(path, new ReplayReadOptions()).Data?.NoFail == true;
        }
    }
}
