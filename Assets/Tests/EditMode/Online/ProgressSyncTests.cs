using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using RockHero.Sync;
using YARG.Online.Progress;

namespace YARG.Tests.EditMode.Online
{
    /// <summary>
    /// Syncs two copies, each with a real score database in a temp folder, with a server in memory.
    /// </summary>
    public class ProgressSyncTests
    {
        private const string ACCOUNT = "owner";
        private const string SONG = "00112233445566778899AABBCCDDEEFF00112233";
        private static readonly DateTime Start = new DateTime(2026, 12, 24, 20, 0, 0).AddTicks(1234567);
        private static readonly Guid Player = new("11111111-1111-1111-1111-111111111111");
        private static readonly Guid Career = new("22222222-2222-2222-2222-222222222222");
        private static readonly Guid Tier = new("33333333-3333-3333-3333-333333333333");

        private string _root;
        private FakeServer _server;
        private Copy _a;
        private Copy _b;

        [SetUp]
        public void SetUp()
        {
            _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "rockhero-progress-" + Guid.NewGuid().ToString("N"))).FullName;
            _server = new FakeServer();
            _a = new Copy(Path.Combine(_root, "a.db"));
            _b = new Copy(Path.Combine(_root, "b.db"));
        }

        [TearDown]
        public void TearDown()
        {
            _a.Dispose();
            _b.Dispose();
            Directory.Delete(_root, true);
        }

        #region Items

        private static PlayerData CreatePlayer() => new() { Id = Player, Name = "Sync test" };

        private static PlayData CreatePlay(int minute, int score = 1000) => new()
        {
            Game = new PlayGame { Date = Start.AddMinutes(minute), Song = SONG, Name = "Song", BandScore = score, BandStars = 5, Speed = 1f },
            Scores =
            {
                new PlayScore
                {
                    Player = Player, Instrument = "FiveFretGuitar", Difficulty = "Expert", Score = score, Stars = 5, NotesHit = 9,
                    NotesMissed = 1, Percent = 0.9f,
                },
            },
            Achievements = { CreateRow(minute) },
        };

        private static PlayData CreateFailedPlay(int minute) => new() { Achievements = { CreateRow(minute) } };

        private static JObject CreateRow(int minute) => new()
        {
            ["sessionId"] = new Guid(minute, 1, 1, new byte[8]).ToString(), ["date"] = $"2026-12-24T20:{minute:00}:00.1234567",
            ["counts"] = true, ["playerId"] = Player.ToString(), ["title"] = "2026-12-24T00:00:00", ["accuracy"] = 90.123456789,
        };

        private static CareerData CreateCareer(int number, bool deleted, params int[] minutes) => new()
        {
            Career = Career, Players = { Player }, Number = number, Version = 1, Created = Start, Deleted = deleted,
            LastPlayed = Start.AddMinutes(minutes.DefaultIfEmpty(0).Max()),
            Songs = minutes.Select(minute => new CareerSongData
            {
                Id = new Guid(minute, 2, 2, new byte[8]), Tier = Tier, Song = SONG, Play = CreatePlay(minute).Key, Stars = 5, Score = 1000,
                Date = Start.AddMinutes(minute),
            }).ToList(),
            Tiers = { new CareerTierData { Id = Tier, Unlocked = Start, Seen = true } },
        };

        private static ChallengeData CreateChallenge(DateTime? completed, params (int Minute, int Result)[] attempts) => new()
        {
            Player = Player, Challenge = "daily-2026-12-24", Completed = completed,
            Runs = { new ChallengeRunData { Started = Start, Difficulty = 4 } },
            Attempts = attempts.Select(attempt => new ChallengeAttemptData
            {
                Started = Start.AddMinutes(attempt.Minute), Run = Start, Result = attempt.Result, Seconds = 12.3456789, Percent = 0.123f,
            }).ToList(),
        };

        private static TourData CreateTour(int minute, int gigs, int tips, bool ended = false) => new()
        {
            Player = Player, Tour = "garage", Started = Start.AddMinutes(minute), Ended = ended ? Start.AddMinutes(minute + 30) : null,
            Run = new JObject { ["tipsEarned"] = tips, ["gigs"] = new JArray(Enumerable.Range(0, gigs).Select(_ => new JObject())) }.ToString(),
        };

        private static TourProfileData CreateProfile(int steps, params (string Id, int Level)[] upgrades)
        {
            var profile = new TourProfileData { Player = Player, Goals = { ["gigs"] = Enumerable.Repeat(100, steps).ToList() } };
            foreach (var (id, level) in upgrades)
            {
                profile.Upgrades.Add(id, level);
            }

            return profile;
        }

        private static UnlockData CreateUnlock(int step, int minute) =>
            new() { Achievement = "first song", Step = step, Date = Start.AddMinutes(minute), Players = "Sync test" };

        #endregion

        private void AssertSame()
        {
            CollectionAssert.IsNotEmpty(_a.GetAll());
            CollectionAssert.AreEqual(_a.GetAll(), _b.GetAll());
            CollectionAssert.AreEquivalent(_a.GetAll(), _server.Items.Select(item => item.Value.Data).Select(data => data.ToString()));
        }

        private void SyncAll()
        {
            _a.Sync(_server);
            _b.Sync(_server);
            _a.Sync(_server);
        }

        [Test]
        public void EverythingArrivesInAnotherCopy()
        {
            _a.Save(CreatePlayer(), CreatePlay(1), CreateFailedPlay(2), CreateCareer(0, true, 1), CreateCareer(1, false, 1),
                CreateChallenge(Start, (1, 1)), CreateTour(1, 2, 30), CreateTour(0, 5, 90, true), CreateProfile(2, ("health", 1)),
                CreateUnlock(0, 1), new EventData { Name = "credits", Date = Start, Player = "Sync test" });
            int count = _a.GetAll().Count;
            Assert.AreEqual(11, count);
            SyncAll();
            Assert.AreEqual(count, _b.GetAll().Count);
            AssertSame();

            int sent = _server.Sent;
            SyncAll();
            Assert.AreEqual(sent, _server.Sent, "Nothing has changed, so nothing is sent");
        }

        [Test]
        public void BothCopiesKeepWhatTheyDidOffline()
        {
            _a.Save(CreatePlayer());
            SyncAll();
            _a.Save(CreatePlay(1), CreateCareer(0, false, 1), CreateChallenge(null, (1, 2)), CreateUnlock(0, 1), CreateProfile(1));
            _b.Save(CreatePlay(2), CreateCareer(0, false, 2), CreateChallenge(Start, (2, 1)), CreateUnlock(0, 2), CreateProfile(3));
            SyncAll();
            AssertSame();

            var career = _a.Get<CareerData>().Single();
            Assert.AreEqual(2, career.Songs.Count);
            Assert.IsTrue(career.Songs.All(song => song.Play != null));
            Assert.AreEqual(Start.AddMinutes(2), career.LastPlayed);
            var challenge = _a.Get<ChallengeData>().Single();
            Assert.AreEqual(2, challenge.Attempts.Count);
            Assert.AreEqual(Start, challenge.Completed);
            Assert.AreEqual(Start.AddMinutes(1), _b.Get<UnlockData>().Single().Date);
            Assert.AreEqual(3, _a.Get<TourProfileData>().Single().Goals["gigs"].Count);
        }

        [Test]
        public void ACopiedSaveGivesNoDoubles()
        {
            var items = new ProgressData[]
            {
                CreatePlayer(), CreatePlay(1), CreateCareer(0, false, 1), CreateChallenge(Start, (1, 1)), CreateTour(1, 1, 1), CreateUnlock(0, 1),
            };
            _a.Save(items);
            _b.Save(items);
            SyncAll();
            AssertSame();
            Assert.AreEqual(items.Length, _a.GetAll().Count);
        }

        [Test]
        public void SongsMoveAlongWhenTheOtherCopyStartedTheCareerAgain()
        {
            _a.Save(CreatePlayer(), CreatePlay(1), CreateCareer(0, false, 1));
            SyncAll();
            _a.Save(CreatePlay(2), CreateCareer(0, true, 1), CreateCareer(1, false, 2));
            _b.Save(CreatePlay(3), CreateCareer(0, false, 1, 3));
            SyncAll();
            _b.Sync(_server);
            AssertSame();
            var careers = _b.Get<CareerData>().OrderBy(career => career.Number).ToList();
            Assert.AreEqual(2, careers.Count);
            Assert.IsTrue(careers[0].Deleted);
            Assert.IsFalse(careers[1].Deleted);
            CollectionAssert.AreEquivalent(new[] { 2, 3 }.Select(minute => Start.AddMinutes(minute)), careers[1].Songs.Select(song => song.Date));
        }

        [Test]
        public void TheRunThatWentFurthestStays([Values] bool furthestSyncsFirst)
        {
            _a.Save(CreatePlayer(), CreateTour(0, 1, 10));
            SyncAll();
            var (further, other) = furthestSyncsFirst ? (_a, _b) : (_b, _a);
            further.Save(CreateTour(0, 3, 30));
            other.Save(CreateTour(0, 2, 90));
            SyncAll();
            AssertSame();
            StringAssert.Contains("30", _b.Get<TourData>().Single().Run);

            // Giving up on one copy doesn't end what went on in the other
            further.Save(CreateTour(0, 5, 50));
            other.Save(CreateTour(0, 3, 95, true));
            SyncAll();
            AssertSame();
            Assert.IsNull(_a.Get<TourData>().Single().Ended);

            further.Save(CreateTour(0, 6, 60, true));
            other.Save(CreateTour(0, 6, 90));
            SyncAll();
            AssertSame();
            Assert.IsNotNull(_a.Get<TourData>().Single().Ended);
        }

        [Test]
        public void DifferentRunsBothStay()
        {
            _a.Save(CreatePlayer(), CreateTour(0, 1, 10));
            _b.Save(CreatePlayer(), CreateTour(5, 1, 10));
            SyncAll();
            AssertSame();
            Assert.AreEqual(2, _a.Get<TourData>().Count);
        }

        [Test]
        public void UpgradesFollowTheLastChoice()
        {
            _a.Save(CreatePlayer(), CreateProfile(1, ("health", 2)));
            SyncAll();
            _b.Save(CreateProfile(1, ("tips", 1)));
            _b.Sync(_server);
            _a.Sync(_server);
            AssertSame();
            CollectionAssert.AreEqual(new[] { "tips" }, _a.Get<TourProfileData>().Single().Upgrades.Keys);
        }

        [Test]
        public void AnOlderVersionThatComesBackUndoesNothing()
        {
            _a.Save(CreatePlayer(), CreateTour(0, 1, 10), CreateProfile(1, ("health", 1)));
            _a.Sync(_server);
            // Sent, but the answer didn't arrive
            var tour = CreateTour(0, 2, 20);
            var profile = CreateProfile(1, ("health", 2));
            _server.Store(tour.Key, tour.ToJson());
            _server.Store(profile.Key, profile.ToJson());
            var retried = CreateTour(0, 2, 20);
            retried.Run = retried.Run.Replace("{", "{\"retries\":0,");
            _a.Save(retried, CreateProfile(1, ("tips", 2)));
            SyncAll();
            AssertSame();
            StringAssert.Contains("retries", _b.Get<TourData>().Single().Run);
            CollectionAssert.AreEqual(new[] { "tips" }, _b.Get<TourProfileData>().Single().Upgrades.Keys);
        }

        [Test]
        public void BothCopiesChooseTheSameOfWhatIsAsGood()
        {
            _a.Save(CreatePlayer(), CreateTour(0, 1, 10), CreateProfile(1, ("health", 1)));
            SyncAll();
            _a.Save(CreateTour(0, 2, 20), CreateProfile(1, ("tips", 2)));
            var other = CreateTour(0, 2, 20);
            other.Run = other.Run.Replace("{", "{\"retries\":0,");
            var profile = CreateProfile(1, ("health", 2));
            profile.Goals["gigs"][0] += 50;
            _b.Save(other, profile);
            SyncAll();
            SyncAll();
            AssertSame();
            int sent = _server.Sent;
            SyncAll();
            Assert.AreEqual(sent, _server.Sent);
        }

        [Test]
        public void ANewServerGetsEverythingAgain()
        {
            _a.Save(CreatePlayer(), CreatePlay(1), CreateCareer(0, false, 1));
            SyncAll();
            _server = new FakeServer();
            _b.Save(CreatePlay(2));
            SyncAll();
            AssertSame();
            Assert.AreEqual(2, _a.Get<PlayData>().Count);
        }

        [Test]
        public void AnotherCopyCanSendInBetween()
        {
            _a.Save(CreatePlayer(), CreateChallenge(null, (1, 2)));
            SyncAll();
            _a.Save(CreateChallenge(null, (1, 2), (3, 2)));
            _b.Save(CreateChallenge(null, (1, 2), (4, 2)));
            _server.BeforeSend = () => _b.Sync(_server);
            _a.Sync(_server);
            _b.Sync(_server);
            AssertSame();
            Assert.AreEqual(3, _a.Get<ChallengeData>().Single().Attempts.Count);
        }

        [Test]
        public void AFailedSyncGoesOnTheNextTime()
        {
            _a.Save(CreatePlayer(), CreatePlay(1), CreateCareer(0, false, 1));
            _server.BeforeSend = () => throw new SyncException(SyncErrorKind.ServerUnavailable, "Away");
            Assert.Throws<SyncException>(() => _a.Sync(_server));
            SyncAll();
            AssertSame();
        }

        [Test]
        public void AnotherAccountHasToBeAllowed()
        {
            _a.Save(CreatePlayer(), CreatePlay(1));
            _a.Sync(_server);
            var other = new FakeServer();
            Assert.AreEqual(ACCOUNT, Assert.Throws<OtherOwnerException>(() => _a.Sync(other, "friend")).Owner);
            Assert.IsEmpty(other.Items);
            _a.Sync(_server, "OWNER");
        }

        [Test]
        public void ProgressOfANewerGameIsLeftAlone()
        {
            _server.Store("play/1-AA", new JObject { ["format"] = ProgressData.FORMAT + 1 });
            _a.Save(CreatePlayer());
            Assert.Throws<NewerProgressException>(() => _a.Sync(_server));
            Assert.AreEqual(1, _server.Items.Count);
        }

        [Test]
        public void UnknownKindsAreSkipped()
        {
            _server.Store("dance/1", new JObject { ["format"] = 1 });
            _a.Save(CreatePlayer());
            _a.Sync(_server);
            Assert.AreEqual(2, _server.Items.Count);
        }

        [Test]
        public void ManyItemsTakeSeveralSteps()
        {
            _a.Save(Enumerable.Range(0, 1200).Select(i => (ProgressData) new EventData { Name = "e", Date = Start.AddSeconds(i) })
                .Prepend(CreatePlayer()).ToArray());
            SyncAll();
            AssertSame();
            Assert.AreEqual(1201, _b.GetAll().Count);
        }

        [Test]
        public void EveryoneHasOnePlace()
        {
            string file = Path.Combine(_root, "everyone.json");
            _server.Scores = new ScoreList
            {
                Version = "1",
                People = { new ScorePerson { Name = "owner", You = true }, new ScorePerson { Name = "friend" }, new ScorePerson { Name = "third" } },
                Songs =
                {
                    [SONG.ToLowerInvariant()] = new List<SongScore>
                    {
                        new() { Person = 0, Instrument = "FiveFretGuitar", Difficulty = "Expert", Score = 500 },
                        new() { Person = 1, Instrument = "FiveFretGuitar", Difficulty = "Expert", Score = 800 },
                        new() { Person = 1, Instrument = "FiveFretBass", Difficulty = "Expert", Score = 9000 },
                        new() { Person = 2, Instrument = "FiveFretGuitar", Difficulty = "Hard", Score = 800 },
                    },
                },
            };
            var scores = new EveryoneScores(file);
            Assert.IsTrue(scores.IsEmpty);
            Task.Run(() => scores.Update(_server, default)).GetAwaiter().GetResult();
            scores = new EveryoneScores(file);
            Assert.IsTrue(scores.IsCurrent("1", "Owner"));
            Assert.IsFalse(scores.IsCurrent("1", "friend"));
            Assert.IsFalse(scores.IsCurrent("2", "owner"));

            string Get(int own) => string.Join(" ", scores.Get(SONG, new[] { "FiveFretGuitar" }, null,
                new PersonScore { Name = "owner", You = true, Score = own }).Select(score => $"{score.Place}:{score.Name}:{score.Score}"));
            Assert.AreEqual("1:friend:800 1:third:800 3:owner:500", Get(100));
            Assert.AreEqual("1:owner:900 2:friend:800 2:third:800", Get(900));
        }

        /// <summary>One copy of the game. Its classes are in an assembly that tests can't refer to.</summary>
        private sealed class Copy : IDisposable
        {
            private readonly IDisposable _database;
            private readonly Func<IProgressStore> _open;

            public Copy(string file)
            {
                var type = Type.GetType("YARG.Scores.ScoreDatabase, Assembly-CSharp", true);
                _database = (IDisposable) Activator.CreateInstance(type, file);
                object[] args = { type.GetField("_db").GetValue(_database), type.GetProperty("Careers").GetValue(_database),
                    type.GetProperty("Tours").GetValue(_database) };
                _open = () => (IProgressStore) Activator.CreateInstance(Type.GetType("YARG.Scores.ProgressDatabase, Assembly-CSharp", true), args);
            }

            public void Save(params ProgressData[] items)
            {
                var store = _open();
                store.RunInTransaction(() => Array.ForEach(items, store.Save));
            }

            public void Sync(FakeServer server, string account = ACCOUNT) =>
                Task.Run(() => new ProgressSync(_open()).Run(server, account, default)).GetAwaiter().GetResult();

            /// <summary>As text, in a fixed order.</summary>
            public List<string> GetAll() => GetItems().OrderBy(data => data.Key, StringComparer.Ordinal).Select(ToText).ToList();

            public List<T> Get<T>() => GetItems().OfType<T>().ToList();

            private List<ProgressData> GetItems()
            {
                var store = _open();
                List<ProgressData> items = null;
                try
                {
                    // Lists everything only when nothing was synced
                    store.RunInTransaction(() =>
                    {
                        store.ClearSynced();
                        items = store.GetCandidates();
                        throw new OperationCanceledException();
                    });
                }
                catch (OperationCanceledException)
                {
                }

                return items;
            }

            private static string ToText(ProgressData data)
            {
                data.GetHash();
                return data.ToJson().ToString();
            }

            public void Dispose() => _database.Dispose();
        }

        /// <summary>Does what the server does, see docs/api.md in its repository.</summary>
        private sealed class FakeServer : IProgressClient
        {
            private const int PAGE = 500;

            private readonly string _store = Guid.NewGuid().ToString();
            private long _revision;

            public readonly Dictionary<string, (long Revision, JObject Data)> Items = new();
            public int Sent;
            /// <summary>Called once, when the next items come in.</summary>
            public Action BeforeSend;
            public ScoreList Scores;

            public void Store(string key, JObject data) => Items[key] = (++_revision, data);

            private ProgressPage CreatePage(IEnumerable<ProgressItem> items) =>
                new() { Store = _store, Revision = _revision, Scores = "1", Items = items.ToList() };

            public Task<ProgressPage> GetProgress(long after, CancellationToken ct)
            {
                var changed = Items.Where(item => item.Value.Revision > after).OrderBy(item => item.Value.Revision)
                    .Select(item => new ProgressItem { Key = item.Key, Revision = item.Value.Revision, Data = item.Value.Data }).ToList();
                var page = CreatePage(changed.Take(PAGE));
                page.More = changed.Count > PAGE;
                return Task.FromResult(page);
            }

            public Task<ProgressPage> SendProgress(string store, IReadOnlyList<ProgressItem> items, CancellationToken ct)
            {
                var before = BeforeSend;
                BeforeSend = null;
                before?.Invoke();
                if (store != _store)
                {
                    throw new SyncException(SyncErrorKind.StoreChanged, "Changed");
                }

                Assert.LessOrEqual(items.Count, 500);
                Sent += items.Count;
                return Task.FromResult(CreatePage(items.Select(item =>
                {
                    long revision = Items.TryGetValue(item.Key, out var known) ? known.Revision : 0;
                    if (revision == item.Revision)
                    {
                        Store(item.Key, item.Data);
                        return new ProgressItem { Key = item.Key, Revision = _revision };
                    }

                    return JToken.DeepEquals(known.Data, item.Data)
                        ? new ProgressItem { Key = item.Key, Revision = revision }
                        : new ProgressItem { Key = item.Key, Revision = revision, Data = known.Data };
                }).ToList()));
            }

            public Task<ScoreList> GetScores(CancellationToken ct) => Task.FromResult(Scores);

            public void Dispose()
            {
            }
        }
    }
}
