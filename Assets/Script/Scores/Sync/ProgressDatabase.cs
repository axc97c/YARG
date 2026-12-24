using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SQLite;
using YARG.Achievements;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Game;
using YARG.Online.Progress;
using YARG.Player;
using YARG.Tour;

namespace YARG.Scores
{
    /// <summary>
    /// Turns what the score database has into the items that are synced, and back. Remembers in the same file what the server
    /// has, so that a copy or an older version of the file still knows the right things. Create a new one for every sync.
    /// </summary>
    public class ProgressDatabase : IProgressStore
    {
        /// <summary>A profile that existed here before it met the one with the same name on the server.</summary>
        private class PlayerLink
        {
            public Guid LocalId  { get; set; }
            public Guid SharedId { get; set; }
        }

        private readonly SQLiteConnection _db;
        private readonly CareerDatabase _careers;
        private readonly TourDatabase _tours;
        private readonly Dictionary<string, SyncedItem> _synced;
        private readonly Dictionary<Guid, Guid> _sharedIds;
        private readonly Dictionary<Guid, Guid> _localIds;

        public ProgressState State { get; }

        public ProgressDatabase(SQLiteConnection db, CareerDatabase careers, TourDatabase tours)
        {
            _db = db;
            _careers = careers;
            _tours = tours;
            State = db.Query<ProgressState>("SELECT * FROM ProgressState").FirstOrDefault() ?? new ProgressState();
            _synced = db.Query<SyncedItem>("SELECT * FROM ProgressSynced").ToDictionary(item => item.Key);
            var links = db.Query<PlayerLink>("SELECT * FROM ProgressPlayers");
            _sharedIds = links.ToDictionary(link => link.LocalId, link => link.SharedId);
            _localIds = links.ToDictionary(link => link.SharedId, link => link.LocalId);
        }

        public static void CreateTables(SQLiteConnection db)
        {
            db.Execute("CREATE TABLE IF NOT EXISTS ProgressState (Owner TEXT, Store TEXT, Revision INTEGER, SyncedAt INTEGER)");
            db.Execute("CREATE TABLE IF NOT EXISTS ProgressSynced (Key TEXT PRIMARY KEY, Revision INTEGER, Hash TEXT) WITHOUT ROWID");
            db.Execute("CREATE TABLE IF NOT EXISTS ProgressPlayers (LocalId TEXT PRIMARY KEY, SharedId TEXT UNIQUE)");
            db.Execute("CREATE INDEX IF NOT EXISTS IX_AchievementPlay_SessionId ON AchievementPlay(SessionId)");
            db.Execute("CREATE INDEX IF NOT EXISTS IX_AchievementPlay_GameRecordId ON AchievementPlay(GameRecordId)");
        }

        public void SaveState() => RunInTransaction(() =>
        {
            _db.Execute("DELETE FROM ProgressState");
            _db.Execute("INSERT INTO ProgressState (Owner, Store, Revision, SyncedAt) VALUES (?, ?, ?, ?)",
                State.Owner, State.Store, State.Revision, State.SyncedAt);
        });

        /// <summary>Lets the progress be added to another account the next time.</summary>
        public void ForgetOwner()
        {
            State.Owner = null;
            State.Store = null;
            SaveState();
        }

        public SyncedItem GetSynced(string key) => _synced.GetValueOrDefault(key);

        public void SetSynced(IEnumerable<SyncedItem> items)
        {
            foreach (var item in items)
            {
                _db.Execute("INSERT OR REPLACE INTO ProgressSynced (Key, Revision, Hash) VALUES (?, ?, ?)",
                    item.Key, item.Revision, item.Hash);
                _synced[item.Key] = item;
            }
        }

        public void ClearSynced()
        {
            _db.Execute("DELETE FROM ProgressSynced");
            _synced.Clear();
        }

        public void RunInTransaction(Action action) => _db.RunInTransaction(action);

        private Guid ToShared(Guid player) => _sharedIds.GetValueOrDefault(player, player);
        private Guid ToLocal(Guid player) => _localIds.GetValueOrDefault(player, player);

        public List<ProgressData> GetCandidates() => GetPlayers().Concat(GetPlays()).Concat(GetCareers()).Concat(GetChallenges())
            .Concat(GetTours()).Concat(GetUnlocks()).Concat(GetEvents())
            .GroupBy(data => data.Key).Select(same => same.First()).ToList();

        public ProgressData Find(ProgressData like) => like switch
        {
            PlayerData player       => HasPlayer(player.Id) ? player : null,
            PlayData play           => HasPlay(play) ? play : null,
            CareerData career       => GetCareers(career.Career).Find(other => other.Key == career.Key),
            ChallengeData challenge => GetChallenge(ToLocal(challenge.Player), challenge.Challenge),
            TourProfileData profile => _tours.GetProfile(ToLocal(profile.Player)) is { } record ? Read(record) : null,
            TourData tour           => FindRun(tour) is { } record ? Read(record) : null,
            UnlockData unlock       => FindUnlock(unlock) is { } record ? Read(record) : null,
            EventData item          => HasEvent(item) ? item : null,
            _                       => throw new ArgumentException(like.Key),
        };

        public void Save(ProgressData data)
        {
            switch (data)
            {
                case PlayerData player:       AddPlayer(player);      break;
                case PlayData play:           AddPlay(play);          break;
                case CareerData career:       Save(career);           break;
                case ChallengeData challenge: Save(challenge);        break;
                case TourProfileData profile: Save(profile);          break;
                case TourData tour:           Save(tour);             break;
                case UnlockData unlock:       Save(unlock);           break;
                case EventData item:          AddEvent(item);         break;
                default:                      throw new ArgumentException(data.Key);
            }
        }

        private bool Exists(string query, params object[] args) => _db.ExecuteScalar<int>($"SELECT EXISTS ({query})", args) != 0;

        #region Players

        /// <summary>Everyone with progress.</summary>
        private IEnumerable<ProgressData> GetPlayers()
        {
            var names = _db.Query<PlayerInfoRecord>(
                @"SELECT PlayerId AS Id, max(Name) AS Name FROM (
                    SELECT Id AS PlayerId, Name FROM Players
                    UNION ALL SELECT DISTINCT PlayerId, PlayerName FROM AchievementPlay
                    UNION ALL SELECT DISTINCT ProfileId, NULL FROM CareerSaveProfiles
                    UNION ALL SELECT DISTINCT PlayerId, NULL FROM ChallengeAttempts
                    UNION ALL SELECT DISTINCT PlayerId, NULL FROM TourRuns
                    UNION ALL SELECT PlayerId, NULL FROM TourProfiles
                ) GROUP BY PlayerId");
            foreach (var player in names)
            {
                var profile = PlayerContainer.GetProfileById(player.Id);
                var id = ToShared(player.Id);
                if (player.Id == Guid.Empty || profile is { IsBot: true } || _synced.ContainsKey(PlayerData.GetKey(id)))
                {
                    continue;
                }

                yield return new PlayerData { Id = id, Name = profile?.Name ?? player.Name ?? "", Profile = GetSettings(profile) };
            }
        }

        private static JObject GetSettings(YargProfile profile)
        {
            if (profile == null)
            {
                return null;
            }

            var json = JObject.FromObject(profile);
            // Differ between PCs
            json.Remove(nameof(YargProfile.InputCalibrationMilliseconds));
            json.Remove(nameof(YargProfile.InputCalibrationSeconds));
            json.Remove(nameof(YargProfile.AutoConnectOrder));
            return json;
        }

        private bool HasPlayer(Guid id) => _localIds.ContainsKey(id) || PlayerContainer.GetProfileById(id) != null ||
            Exists("SELECT 1 FROM Players WHERE Id = ?", id);

        /// <summary>Someone new to this copy: the profile that has their name already, or a new one.</summary>
        private void AddPlayer(PlayerData player)
        {
            var profile = PlayerContainer.Profiles.FirstOrDefault(profile => !profile.IsBot &&
                string.Equals(profile.Name.Trim(), player.Name.Trim(), StringComparison.OrdinalIgnoreCase) &&
                !_sharedIds.ContainsKey(profile.Id) && !_synced.ContainsKey(PlayerData.GetKey(profile.Id)));
            if (profile != null)
            {
                _db.Execute("INSERT INTO ProgressPlayers (LocalId, SharedId) VALUES (?, ?)", profile.Id, player.Id);
                _sharedIds[profile.Id] = player.Id;
                _localIds[player.Id] = profile.Id;
                return;
            }

            _db.InsertOrReplace(new PlayerInfoRecord { Id = player.Id, Name = player.Name });
            if (player.Profile == null)
            {
                return;
            }

            profile = player.Profile.ToObject<YargProfile>();
            profile.Id = player.Id;
            profile.EnsureValidInstrument();
            PlayerContainer.AddProfile(profile);
            PlayerContainer.SaveProfiles();
        }

        #endregion

        #region Plays

        private static readonly string[] AchievementColumnsLeftOut =
        {
            "id", "gameRecordId",
            // Fields that aren't saved
            "afterFail", "beatBest",
        };

        /// <summary>Those that the server doesn't have.</summary>
        private IEnumerable<ProgressData> GetPlays()
        {
            var records = _db.Query<GameRecord>("SELECT Id, Date, SongChecksum FROM GameRecords")
                .Where(record => !_synced.ContainsKey(GetKey(record))).Select(record => record.Id).ToHashSet();
            if (records.Count > 0)
            {
                int first = records.Min();
                var scores = _db.Query<PlayerScoreRecord>("SELECT * FROM PlayerScores WHERE GameRecordId >= ? ORDER BY Id", first)
                    .ToLookup(score => score.GameRecordId);
                var achievements = _db.Query<AchievementPlay>("SELECT * FROM AchievementPlay WHERE GameRecordId >= ? ORDER BY Id", first)
                    .ToLookup(play => play.GameRecordId);
                foreach (var record in _db.Query<GameRecord>("SELECT * FROM GameRecords WHERE Id >= ?", first))
                {
                    if (records.Contains(record.Id))
                    {
                        yield return Read(record, scores[record.Id], achievements[record.Id]);
                    }
                }
            }

            // Failed songs and Tour
            foreach (var session in _db.Query<AchievementPlay>("SELECT * FROM AchievementPlay WHERE GameRecordId = 0 ORDER BY Id")
                .GroupBy(play => play.SessionId))
            {
                var play = new PlayData { Achievements = session.Select(Read).ToList() };
                if (!_synced.ContainsKey(play.Key))
                {
                    yield return play;
                }
            }
        }

        private static string GetKey(GameRecord record) => PlayData.GetKey(record.Date, ToText(record.SongChecksum));

        private PlayData Read(GameRecord record, IEnumerable<PlayerScoreRecord> scores, IEnumerable<AchievementPlay> achievements) => new()
        {
            Game = new PlayGame
            {
                Date = record.Date,
                Song = ToText(record.SongChecksum),
                Name = record.SongName,
                Artist = record.SongArtist,
                Charter = record.SongCharter,
                GameVersion = record.GameVersion,
                BandScore = record.BandScore,
                BandStars = (int) record.BandStars,
                Speed = record.SongSpeed,
                WithReplay = record.PlayedWithReplay,
                Bots = record.HasBots,
            },
            Scores = scores.Select(score => new PlayScore
            {
                Player = ToShared(score.PlayerId),
                Bot = PlayerContainer.GetProfileById(score.PlayerId) is { IsBot: true },
                Replay = score.IsReplay,
                Instrument = score.Instrument.ToString(),
                Part = score.VocalChartSelection?.ToString(),
                PartSource = score.VocalChartSource?.ToString(),
                Difficulty = score.Difficulty.ToString(),
                EnginePreset = score.EnginePresetId,
                Score = score.Score,
                Stars = (int) score.Stars,
                NotesHit = score.NotesHit,
                NotesMissed = score.NotesMissed,
                Percent = score.Percent,
                FullCombo = score.IsFc,
            }).ToList(),
            Achievements = achievements.Select(Read).ToList(),
        };

        private JObject Read(AchievementPlay play)
        {
            play.PlayerId = ToShared(play.PlayerId);
            return ProgressData.FromRow(play, AchievementColumnsLeftOut);
        }

        private bool HasPlay(PlayData play) => play.Game != null
            ? FindRecord(play.Key) != 0
            : Exists("SELECT 1 FROM AchievementPlay WHERE SessionId = ?", (string) play.Achievements[0]["sessionId"]);

        /// <summary>The id of the saved score with this <see cref="PlayData.Key"/>; 0 if there is none.</summary>
        private int FindRecord(string key)
        {
            // Such as "play/639000000000000000-0123ABCD"
            string[] parts = key?[(key.IndexOf('/') + 1)..].Split('-');
            return parts is { Length: 2 }
                ? _db.ExecuteScalar<int>("SELECT Id FROM GameRecords WHERE Date = ? AND SongChecksum = ?",
                    new DateTime(long.Parse(parts[0])), ToBytes(parts[1]))
                : 0;
        }

        private void AddPlay(PlayData play)
        {
            int recordId = 0;
            if (play.Game != null)
            {
                var record = new GameRecord
                {
                    Date = play.Game.Date,
                    SongChecksum = ToBytes(play.Game.Song),
                    SongName = play.Game.Name,
                    SongArtist = play.Game.Artist,
                    SongCharter = play.Game.Charter,
                    GameVersion = play.Game.GameVersion,
                    BandScore = play.Game.BandScore,
                    BandStars = (StarAmount) play.Game.BandStars,
                    SongSpeed = play.Game.Speed,
                    PlayedWithReplay = play.Game.WithReplay,
                    HasBots = play.Game.Bots,
                };
                _db.Insert(record);
                recordId = record.Id;
                _db.InsertAll(play.Scores.Select(score => new PlayerScoreRecord
                {
                    GameRecordId = recordId,
                    PlayerId = ToLocal(score.Player),
                    IsReplay = score.Replay,
                    Instrument = Enum.Parse<Instrument>(score.Instrument),
                    VocalChartSelection = score.Part == null ? null : Enum.Parse<VocalChartSelection>(score.Part),
                    VocalChartSource = score.PartSource == null ? null : Enum.Parse<Instrument>(score.PartSource),
                    Difficulty = Enum.Parse<Difficulty>(score.Difficulty),
                    EnginePresetId = score.EnginePreset,
                    Score = score.Score,
                    Stars = (StarAmount) score.Stars,
                    NotesHit = score.NotesHit,
                    NotesMissed = score.NotesMissed,
                    Percent = score.Percent,
                    IsFc = score.FullCombo,
                }), false);
            }

            // In the same step as the score, or the achievements would make their own rows for it
            _db.InsertAll(play.Achievements.Select(json =>
            {
                var row = ProgressData.ToRow<AchievementPlay>(json);
                row.PlayerId = ToLocal(row.PlayerId);
                row.GameRecordId = recordId;
                return row;
            }), false);
        }

        private static string ToText(byte[] hash) => BitConverter.ToString(hash).Replace("-", "");

        private static byte[] ToBytes(string hash) =>
            Enumerable.Range(0, hash.Length / 2).Select(i => Convert.ToByte(hash.Substring(i * 2, 2), 16)).ToArray();

        #endregion

        #region Careers

        private List<CareerData> GetCareers() => _db.Query<CareerSaves>("SELECT DISTINCT CareerId FROM CareerSaves")
            .SelectMany(save => GetCareers(save.CareerId)).ToList();

        /// <summary>All saves of one career, also those from before it was started again.</summary>
        private List<CareerData> GetCareers(Guid career)
        {
            var saves = new List<CareerData>();
            foreach (var (save, players, number) in GetSaves(career))
            {
                saves.Add(new CareerData
                {
                    Career = career,
                    Players = players,
                    Number = number,
                    Version = save.CareerVersion,
                    Created = save.CreatedAt,
                    LastPlayed = save.LastPlayedAt,
                    Completed = save.CompletedAt,
                    Deleted = save.IsDeleted,
                    Songs = _careers.GetSongCompletions(save.Id).GroupBy(song => (song.CareerSongId, song.CompletedAt))
                        .Select(same => same.First()).Select(song => new CareerSongData
                        {
                            Id = song.CareerSongId,
                            Tier = song.TierId,
                            TierIndex = song.TierIndex,
                            SongIndex = song.SongIndex,
                            Song = song.SongChecksum == null ? null : ToText(song.SongChecksum),
                            Play = _db.Find<GameRecord>(song.GameRecordId) is { } record ? GetKey(record) : null,
                            Stars = song.BandStars,
                            Score = song.BandScore,
                            Date = song.CompletedAt,
                            Source = (int) song.Source,
                        }).ToList(),
                    Tiers = _careers.GetTierProgress(save.Id).GroupBy(tier => tier.TierId)
                        .Select(same => same.First()).Select(tier => new CareerTierData
                        {
                            Id = tier.TierId,
                            Index = tier.TierIndex,
                            Unlocked = tier.UnlockedAt,
                            Completed = tier.CompletedAt,
                            Seen = tier.UnlockSeen,
                            BonusSeen = tier.CompletionBonusSeen,
                        }).ToList(),
                });
            }

            return saves;
        }

        /// <summary>The number counts the saves of the same players, oldest first. The players are shared ids.</summary>
        private List<(CareerSaves Save, List<Guid> Players, int Number)> GetSaves(Guid career)
        {
            var members = _db.Query<CareerSaveProfiles>(
                @"SELECT * FROM CareerSaveProfiles WHERE CareerSaveId IN (SELECT Id FROM CareerSaves WHERE CareerId = ?)", career)
                .ToLookup(member => member.CareerSaveId, member => ToShared(member.ProfileId));
            return _db.Query<CareerSaves>("SELECT * FROM CareerSaves WHERE CareerId = ? ORDER BY Id", career)
                .Select(save => (Save: save, Players: members[save.Id].Distinct().OrderBy(id => id).ToList()))
                .GroupBy(item => string.Join("+", item.Players))
                .SelectMany(same => same.Select((item, number) => (item.Save, item.Players, number)))
                .ToList();
        }

        private void Save(CareerData career)
        {
            var save = GetSaves(career.Career).FirstOrDefault(item =>
                item.Number == career.Number && item.Players.SequenceEqual(career.Players.OrderBy(id => id))).Save;
            bool isNew = save == null;
            save ??= new CareerSaves { CareerId = career.Career };
            save.CareerVersion = career.Version;
            save.CreatedAt = career.Created;
            save.LastPlayedAt = career.LastPlayed;
            save.CompletedAt = career.Completed;
            save.IsDeleted = career.Deleted;
            if (isNew)
            {
                _db.Insert(save);
                _db.InsertAll(career.Players.Select(player =>
                    new CareerSaveProfiles { CareerSaveId = save.Id, ProfileId = ToLocal(player) }), false);
            }
            else
            {
                _db.Update(save);
            }

            AddSongs(save.Id, career);
        }

        public void AddToCareer(CareerData missed) => AddSongs(
            _careers.GetOrCreateSave(missed.Career, missed.Version, missed.Players.Select(ToLocal).ToList()), missed);

        private void AddSongs(int saveId, CareerData career)
        {
            var songs = _careers.GetSongCompletions(saveId).ToLookup(song => (song.CareerSongId, song.CompletedAt));
            foreach (var song in career.Songs)
            {
                int recordId = FindRecord(song.Play);
                var existing = songs[(song.Id, song.Date)].FirstOrDefault();
                if (existing == null)
                {
                    _db.Insert(new CareerSongCompletions
                    {
                        CareerSaveId = saveId,
                        CareerId = career.Career,
                        TierId = song.Tier,
                        TierIndex = song.TierIndex,
                        CareerSongId = song.Id,
                        SongIndex = song.SongIndex,
                        SongChecksum = song.Song == null ? null : ToBytes(song.Song),
                        GameRecordId = recordId,
                        BandStars = song.Stars,
                        BandScore = song.Score,
                        CompletedAt = song.Date,
                        Source = (CareerCompletionSource) song.Source,
                    });
                }
                else if (existing.GameRecordId != recordId && recordId != 0)
                {
                    // The song came in before its score
                    existing.GameRecordId = recordId;
                    _db.Update(existing);
                }
            }

            var tiers = _careers.GetTierProgress(saveId).ToLookup(tier => tier.TierId);
            foreach (var tier in career.Tiers)
            {
                var row = tiers[tier.Id].FirstOrDefault() ??
                    new CareerTierProgress { CareerSaveId = saveId, TierId = tier.Id, TierIndex = tier.Index };
                row.UnlockedAt = ProgressRules.Earliest(row.UnlockedAt, tier.Unlocked);
                row.CompletedAt = ProgressRules.Earliest(row.CompletedAt, tier.Completed);
                row.UnlockSeen |= tier.Seen;
                row.CompletionBonusSeen |= tier.BonusSeen;
                if (row.Id == 0)
                {
                    _db.Insert(row);
                }
                else
                {
                    _db.Update(row);
                }
            }
        }

        #endregion

        #region Challenges

        private IEnumerable<ProgressData> GetChallenges() => _db.Query<ChallengeCompletion>(
                @"SELECT PlayerId, ChallengeId FROM ChallengeAttempts UNION SELECT PlayerId, ChallengeId FROM ChallengeRuns
                UNION SELECT PlayerId, ChallengeId FROM ChallengeCompletions")
            .Select(item => GetChallenge(item.PlayerId, item.ChallengeId));

        private List<T> QueryChallenge<T>(string table, Guid player, string challenge) where T : new() =>
            _db.Query<T>($"SELECT * FROM {table} WHERE PlayerId = ? AND ChallengeId = ? ORDER BY Id", player, challenge);

        /// <returns>Null if the player hasn't tried it.</returns>
        private ChallengeData GetChallenge(Guid player, string challenge)
        {
            var completions = QueryChallenge<ChallengeCompletion>("ChallengeCompletions", player, challenge);
            var runs = QueryChallenge<ChallengeRun>("ChallengeRuns", player, challenge);
            var attempts = QueryChallenge<ChallengeAttempt>("ChallengeAttempts", player, challenge);
            if (completions.Count + runs.Count + attempts.Count == 0)
            {
                return null;
            }

            return new ChallengeData
            {
                Player = ToShared(player),
                Challenge = challenge,
                Completed = completions.Count == 0 ? null : completions.Min(completion => completion.CompletedAt),
                Runs = runs.GroupBy(run => run.StartedAt).Select(same => same.First()).Select(run => new ChallengeRunData
                {
                    Started = run.StartedAt,
                    Instrument = (int) run.Instrument,
                    Difficulty = (int) run.Difficulty,
                }).ToList(),
                Attempts = attempts.GroupBy(attempt => (attempt.StartedAt, attempt.SongIndex)).Select(same => same.First())
                    .Select(attempt => new ChallengeAttemptData
                    {
                        Started = attempt.StartedAt,
                        Run = runs.Find(run => run.Id == attempt.RunId)?.StartedAt,
                        Song = attempt.SongIndex,
                        Instrument = (int) attempt.Instrument,
                        Difficulty = (int) attempt.Difficulty,
                        Result = (int) attempt.Result,
                        Seconds = attempt.Seconds,
                        Score = attempt.Score,
                        Stars = attempt.Stars,
                        Percent = attempt.Percent,
                        NotesHit = attempt.NotesHit,
                        NotesMissed = attempt.NotesMissed,
                        Streak = attempt.Streak,
                        Speed = attempt.Speed,
                        Meter = attempt.Meter,
                        PreviousBest = attempt.PreviousBest,
                    }).ToList(),
            };
        }

        private void Save(ChallengeData challenge)
        {
            var player = ToLocal(challenge.Player);
            var completion = QueryChallenge<ChallengeCompletion>("ChallengeCompletions", player, challenge.Challenge).FirstOrDefault();
            if (challenge.Completed is { } completed)
            {
                if (completion == null)
                {
                    _db.Insert(new ChallengeCompletion { ChallengeId = challenge.Challenge, PlayerId = player, CompletedAt = completed });
                }
                else
                {
                    completion.CompletedAt = completed;
                    _db.Update(completion);
                }
            }

            var runs = QueryChallenge<ChallengeRun>("ChallengeRuns", player, challenge.Challenge);
            foreach (var run in challenge.Runs.Where(run => !runs.Exists(other => other.StartedAt == run.Started)).ToList())
            {
                var row = new ChallengeRun
                {
                    ChallengeId = challenge.Challenge,
                    PlayerId = player,
                    StartedAt = run.Started,
                    Instrument = (Instrument) run.Instrument,
                    Difficulty = (Difficulty) run.Difficulty,
                };
                _db.Insert(row);
                runs.Add(row);
            }

            var attempts = QueryChallenge<ChallengeAttempt>("ChallengeAttempts", player, challenge.Challenge);
            foreach (var attempt in challenge.Attempts)
            {
                var row = attempts.Find(other => other.StartedAt == attempt.Started && other.SongIndex == attempt.Song) ??
                    new ChallengeAttempt
                    {
                        ChallengeId = challenge.Challenge,
                        PlayerId = player,
                        StartedAt = attempt.Started,
                        SongIndex = attempt.Song,
                    };
                if (row.Id != 0 && (int) row.Result == attempt.Result)
                {
                    continue;
                }

                row.RunId = runs.Find(run => run.StartedAt == attempt.Run)?.Id ?? 0;
                row.Instrument = (Instrument) attempt.Instrument;
                row.Difficulty = (Difficulty) attempt.Difficulty;
                row.Result = (ChallengeAttemptResult) attempt.Result;
                row.Seconds = attempt.Seconds;
                row.Score = attempt.Score;
                row.Stars = attempt.Stars;
                row.Percent = attempt.Percent;
                row.NotesHit = attempt.NotesHit;
                row.NotesMissed = attempt.NotesMissed;
                row.Streak = attempt.Streak;
                row.Speed = attempt.Speed;
                row.Meter = attempt.Meter;
                row.PreviousBest = attempt.PreviousBest;
                if (row.Id == 0)
                {
                    _db.Insert(row);
                }
                else
                {
                    _db.Update(row);
                }
            }
        }

        #endregion

        #region Tours

        private IEnumerable<ProgressData> GetTours() => _db.Query<TourProfileRecord>("SELECT * FROM TourProfiles").Select(Read)
            .Concat<ProgressData>(_tours.GetAllRuns().Select(Read));

        private TourData Read(TourRunRecord run) => new()
        {
            Player = ToShared(run.PlayerId),
            Tour = run.TourId,
            Started = run.StartedAt,
            Ended = run.EndedAt,
            Run = run.Data,
        };

        private TourProfileData Read(TourProfileRecord record)
        {
            var profile = JsonConvert.DeserializeObject<TourProfile>(record.Data);
            var data = new TourProfileData { Player = ToShared(record.PlayerId) };
            foreach (var goal in profile.Goals)
            {
                data.Goals.Add(goal.Key, goal.Value);
            }

            foreach (var upgrade in profile.Upgrades.Where(upgrade => upgrade.Value > 0))
            {
                data.Upgrades.Add(upgrade.Key, upgrade.Value);
            }

            return data;
        }

        private TourRunRecord FindRun(TourData tour) => _tours.GetRuns(ToLocal(tour.Player))
            .Find(run => run.StartedAt == tour.Started && run.TourId == tour.Tour);

        private void Save(TourData tour)
        {
            var record = FindRun(tour) ??
                new TourRunRecord { PlayerId = ToLocal(tour.Player), TourId = tour.Tour, StartedAt = tour.Started };
            record.EndedAt = tour.Ended;
            record.Data = tour.Run;
            _tours.Save(record);
        }

        private void Save(TourProfileData profile) => _tours.Save(new TourProfileRecord
        {
            PlayerId = ToLocal(profile.Player),
            Data = JsonConvert.SerializeObject(new TourProfile
            {
                Goals = new Dictionary<string, List<int>>(profile.Goals),
                Upgrades = new Dictionary<string, int>(profile.Upgrades),
            }),
        });

        #endregion

        #region Achievements

        private IEnumerable<ProgressData> GetUnlocks() => _db.Query<AchievementUnlock>("SELECT * FROM AchievementUnlock").Select(Read);

        private static UnlockData Read(AchievementUnlock unlock) => new()
        {
            Achievement = unlock.AchievementId,
            Step = unlock.Step,
            Date = unlock.Date,
            Players = unlock.Players,
            Song = unlock.Song,
            Artist = unlock.Artist,
        };

        private AchievementUnlock FindUnlock(UnlockData unlock) => _db.FindWithQuery<AchievementUnlock>(
            "SELECT * FROM AchievementUnlock WHERE AchievementId = ? AND Step = ?", unlock.Achievement, unlock.Step);

        private void Save(UnlockData unlock)
        {
            // Another copy has announced it already
            var record = FindUnlock(unlock) ??
                new AchievementUnlock { AchievementId = unlock.Achievement, Step = unlock.Step, Shown = true };
            record.Date = unlock.Date;
            record.Players = unlock.Players;
            record.Song = unlock.Song;
            record.Artist = unlock.Artist;
            if (record.Id == 0)
            {
                _db.Insert(record);
            }
            else
            {
                _db.Update(record);
            }
        }

        private IEnumerable<ProgressData> GetEvents() => _db.Query<AchievementEvent>("SELECT * FROM AchievementEvent")
            .Select(item => new EventData { Name = item.Name, Date = item.Date, Player = item.PlayerName })
            .Where(item => !_synced.ContainsKey(item.Key));

        private bool HasEvent(EventData item) =>
            Exists("SELECT 1 FROM AchievementEvent WHERE Name = ? AND Date = ?", item.Name, item.Date);

        private void AddEvent(EventData item) =>
            _db.Insert(new AchievementEvent { Name = item.Name, Date = item.Date, PlayerName = item.Player });

        #endregion
    }
}
