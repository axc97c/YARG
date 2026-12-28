using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using RockHero.Sync;
using YARG.Online;

namespace YARG.Tests.EditMode.Online
{
    /// <summary>
    /// Updates a small copy in a temp folder from a server in memory.
    /// </summary>
    public class UpdaterTests
    {
        private const string CODE = "Data/Code.dll";
        private static readonly DateTime Now = new(2026, 12, 24, 20, 0, 0, DateTimeKind.Utc);

        private string _root;
        private string _game;
        private string _songs;
        private FakeServer _server;
        private Updater _updater;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "rockhero-updater-" + Guid.NewGuid().ToString("N"));
            _game = Directory.CreateDirectory(Path.Combine(_root, "Game")).FullName;
            _songs = Directory.CreateDirectory(Path.Combine(_root, "Songs")).FullName;
            ServerConnection.Initialize(Path.Combine(_root, "saves"), _game, "v1", _root);
            string profile = ServerConnection.Folders.ProfileFolder;
            new AccountStore(profile).Save(new Account { Server = "https://rockhero.test", Name = "owner", Access = "full", Key = "rh_key" });
            new InstallStore(profile).Save(new InstallInfo { GameFolder = _game, SongsFolder = _songs });

            _server = new FakeServer();
            _server.Publish("songs", ("A/One.sng", "one"), ("A/Two.sng", "two"));
            _server.PublishGame("1", ("RockHero.exe", "game 1"), (CODE, "code 1"));
            File.WriteAllText(Path.Combine(_game, "RockHero.exe"), "game 1");
            Directory.CreateDirectory(Path.Combine(_game, "Data"));
            File.WriteAllText(Path.Combine(_game, CODE), "code 1");
            File.SetLastWriteTimeUtc(Path.Combine(_game, CODE), DateTime.UtcNow.AddHours(-1));
            CreateUpdater();
        }

        [TearDown]
        public void TearDown()
        {
            _server.Gate.TrySetResult(true);
            _updater.Stop();
            Directory.Delete(_root, true);
        }

        // Without the list of protected folders of this PC
        private void CreateUpdater(string gameCode = CODE, string protectedFolders = null) => _updater = new Updater(() => _server,
            gameCode, () => new[] { _songs }, new SyncOptions
            {
                RetryDelays = new TimeSpan[0],
                ProtectedFoldersFile = protectedFolders ?? Path.Combine(_root, "none.json"),
            });

        /// <summary>The test blocks its own thread, so nothing may have to come back to it.</summary>
        private static void Run(Func<Task> work) => Task.Run(work).GetAwaiter().GetResult();

        private string[] SongFiles => Directory.GetFiles(_songs, "*.sng", SearchOption.AllDirectories).Select(Path.GetFileName).OrderBy(name => name).ToArray();

        private void Update()
        {
            Run(_updater.Check);
            Run(_updater.Download);
            Run(_updater.InstallContent);
        }

        [Test]
        public void ContentIsDownloadedFirstAndInstalledLater()
        {
            Run(_updater.Check);
            Assert.AreEqual(UpdateStep.Found, _updater.Step);
            Assert.AreEqual(2, _updater.Update.ContentPlan.Groups["songs"].New);
            long size = _updater.Update.DownloadBytes;

            Run(_updater.Download);
            Assert.AreEqual(UpdateStep.Downloaded, _updater.Step);
            Assert.IsEmpty(SongFiles);

            Run(_updater.InstallContent);
            Assert.AreEqual(UpdateStep.Installing, _updater.Step);
            Assert.IsTrue(_updater.Result.IsComplete);
            Assert.AreEqual(size, _updater.Progress.GetStatus().Total);
            CollectionAssert.AreEqual(new[] { "One.sng", "Two.sng" }, SongFiles);

            Run(_updater.Check);
            Assert.AreEqual(UpdateStep.UpToDate, _updater.Step);
        }

        [Test]
        public void QuietCheckFindsWhatIsNew()
        {
            Run(() => _updater.CheckQuietly(Now));

            Assert.AreEqual(UpdateStep.Found, _updater.Step);
            Assert.IsNull(_updater.Update.GamePlan);

            Run(_updater.Download);
            Assert.AreEqual(UpdateStep.Downloaded, _updater.Step);
        }

        [Test]
        public void QuietCheckHasNothingToSay([Values("same", "early", "away", "error", "not connected")] string why)
        {
            Update();
            Run(_updater.Check);
            _server.Publish("songs", ("A/One.sng", "one"), ("A/Two.sng", "two"), ("A/Three.sng", "three"));
            var time = DateTime.UtcNow.AddHours(1);
            switch (why)
            {
                case "same":
                    _server.Publish("songs", ("A/One.sng", "one"), ("A/Two.sng", "two"));
                    break;
                case "early":
                    time = DateTime.UtcNow.AddMinutes(5);
                    break;
                case "away":
                    _server.Error = new SyncException(SyncErrorKind.ServerUnavailable, "Away.");
                    break;
                case "error":
                    _server.Error = new SyncException(SyncErrorKind.KeyInvalid, "Sign in again.");
                    break;
                case "not connected":
                    ServerConnection.SignOut();
                    break;
            }

            Run(() => _updater.CheckQuietly(time));

            Assert.IsFalse(_updater.Step is UpdateStep.Found or UpdateStep.Failed);
            Assert.IsNull(_updater.Error);
        }

        [Test]
        public void ReleaseWithEqualFilesIsOnlyRecorded()
        {
            Update();
            Run(_updater.Check);
            _server.PublishGame("2", ("RockHero.exe", "game 1"), (CODE, "code 1"));

            Run(() => _updater.CheckQuietly(DateTime.UtcNow.AddHours(1)));

            Assert.AreNotEqual(UpdateStep.Found, _updater.Step);
            Assert.AreEqual("2", new InstallStore(ServerConnection.Folders.ProfileFolder).Load().GameRelease);
        }

        [Test]
        public void OlderReleaseThanABuildFromThisPcIsIgnored([Values] bool quietly)
        {
            Update();
            Run(_updater.Check);
            _server.PublishGame("2", ("RockHero.exe", "game 2"), (CODE, "code 1"));
            var published = _server.Game.PublishedAt.Value.UtcDateTime;
            _server.Publish("songs", ("A/One.sng", "one"), ("A/Two.sng", "two"), ("A/Three.sng", "three"));
            File.SetLastWriteTimeUtc(Path.Combine(_game, CODE), published.AddSeconds(1));

            Run(() => quietly ? _updater.CheckQuietly(DateTime.UtcNow.AddHours(1)) : _updater.Check());

            Assert.IsNull(_updater.Update.GamePlan);
            Assert.AreEqual("three".Length, _updater.Update.DownloadBytes);
            File.SetLastWriteTimeUtc(Path.Combine(_game, CODE), published.AddSeconds(-1));
            Run(_updater.Check);
            Assert.IsTrue(_updater.Update.HasGameUpdate);
        }

        [Test]
        public void InstalledGameGetsReleasesFromBeforeItWasDownloaded()
        {
            Update();
            Run(_updater.Check);
            File.WriteAllText(Path.Combine(_game, "RockHero.exe"), "damaged");
            _server.Game.PublishedAt = DateTimeOffset.UtcNow.AddDays(-1);

            Run(_updater.Check);

            Assert.IsTrue(_updater.Update.HasGameUpdate);
        }

        [Test]
        public void EditorNeverGetsAGame()
        {
            CreateUpdater(null);
            _server.PublishGame("2", ("RockHero.exe", "game 2"));

            Run(_updater.Check);

            Assert.IsNull(_updater.Update.GamePlan);
            Assert.IsFalse(_updater.Update.HasGameUpdate);
        }

        [Test]
        public void MovedSongsAreUsedFromWhereTheyAre()
        {
            Update();
            string old = _songs;
            _songs = Path.Combine(_root, "Moved");
            Directory.Move(old, _songs);

            Run(_updater.Check);

            Assert.AreEqual(UpdateStep.UpToDate, _updater.Step);
            Assert.AreEqual(_songs, ServerConnection.Install.SongsFolder);
            Assert.IsFalse(Directory.Exists(old));
        }

        [Test]
        public void SongsFolderIsNeeded([Values] bool quietly)
        {
            _songs = Path.Combine(_root, "Missing");

            Run(() => quietly ? _updater.CheckQuietly(Now) : _updater.Check());

            Assert.AreEqual(quietly ? UpdateStep.None : UpdateStep.Failed, _updater.Step);
            Assert.AreEqual(quietly, _updater.Error is not DirectoryNotFoundException);
        }

        [Test]
        public void ProblemsAreShownBeforeTheGameIsUpdated()
        {
            Update();
            _server.Publish("songs", ("A/One.sng", "new one"), ("A/Two.sng", "new two"));
            _server.PublishGame("2", ("RockHero.exe", "game 2"), (CODE, "code 1"));
            Directory.CreateDirectory(Path.Combine(_game, "Updater"));
            File.WriteAllText(Updater.InstallerPath, "setup");
            Run(_updater.Check);
            Run(_updater.Download);

            using (File.Open(Path.Combine(_songs, "A", "One.sng"), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Run(_updater.InstallContent);
            }

            Assert.AreEqual(UpdateStep.Downloaded, _updater.Step);
            Assert.AreEqual("A/One.sng", _updater.Result.Problems.Single().Path);
            Assert.AreEqual("new two", File.ReadAllText(Path.Combine(_songs, "A", "Two.sng")));

            // Going on only leaves the game, and doesn't try the files again
            Run(async () => Assert.IsFalse(await _updater.InstallContent()));
            Assert.IsTrue(_updater.Update.HasGameUpdate);
        }

        [Test]
        public void FilesThatCannotBeReadAreNotUpToDate()
        {
            Update();
            string song = Path.Combine(_songs, "A", "One.sng");
            // Has to be read again to know that it is still the same
            File.SetLastWriteTimeUtc(song, Now);
            using (File.Open(song, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Run(_updater.Check);
            }

            Assert.AreEqual(UpdateStep.UpToDate, _updater.Step);
            Assert.AreEqual("A/One.sng", _updater.Result.Problems.Single().Path);

            Run(_updater.Check);
            Assert.IsNull(_updater.Result);
        }

        [Test]
        public void GameIsOnlyDownloadedNextToTheOldOne()
        {
            Update();
            _server.PublishGame("2", ("RockHero.exe", "game 2"));
            Directory.CreateDirectory(Path.Combine(_game, "Updater"));
            File.WriteAllText(Updater.InstallerPath, "setup");

            Run(_updater.Check);
            Run(_updater.Download);

            Assert.AreEqual(UpdateStep.Downloaded, _updater.Step);
            Assert.AreEqual("game 1", File.ReadAllText(Path.Combine(_game, "RockHero.exe")));
            Run(async () => Assert.IsFalse(await _updater.InstallContent()));
        }

        [Test]
        public void GameNeedsAnInstaller()
        {
            Update();
            _server.PublishGame("2", ("RockHero.exe", "game 2"));

            Run(_updater.Check);
            Run(_updater.Download);

            Assert.AreEqual(UpdateStep.Failed, _updater.Step);
            Assert.IsInstanceOf<FileNotFoundException>(_updater.Error);
        }

        [Test]
        public void SongPausesTheDownloadAndItGoesOnAfterwards()
        {
            Run(_updater.Check);
            _server.Gate = new TaskCompletionSource<bool>();
            var download = Task.Run(_updater.Download);
            Assert.IsTrue(SpinWait.SpinUntil(() => _server.Waiting > 0, 10_000));

            _updater.PauseForSong();
            Assert.AreEqual(UpdateStep.Paused, _updater.Step);
            download.Wait();
            Assert.AreEqual(UpdateStep.Paused, _updater.Step);
            Assert.AreEqual(0, _server.Waiting, "Nothing is downloaded during a song");
            Run(() => _updater.CheckQuietly(DateTime.UtcNow.AddHours(1)));
            Assert.AreEqual(UpdateStep.Paused, _updater.Step);

            _server.Gate.SetResult(true);
            Run(_updater.ContinueAfterSong);
            Assert.AreEqual(UpdateStep.Downloaded, _updater.Step);
        }

        [Test]
        public void StoppedDownloadWaitsForThePlayer()
        {
            Run(_updater.Check);
            _server.Gate = new TaskCompletionSource<bool>();
            var download = Task.Run(_updater.Download);
            Assert.IsTrue(SpinWait.SpinUntil(() => _server.Waiting > 0, 10_000));

            _updater.Stop();
            _updater.PauseForSong();
            Run(_updater.ContinueAfterSong);
            Assert.AreEqual(UpdateStep.Stopped, _updater.Step);

            // Straight away, while the old one may still be busy
            _server.Gate.SetResult(true);
            Run(_updater.Download);
            download.Wait();
            Assert.AreEqual(UpdateStep.Downloaded, _updater.Step);
        }

        [Test]
        public void FailedDownloadCanBeTriedAgain()
        {
            Run(_updater.Check);
            _server.Error = new SyncException(SyncErrorKind.ServerUnavailable, "The server can't be reached right now.");
            Run(_updater.Download);
            Assert.AreEqual(UpdateStep.Failed, _updater.Step);
            Assert.AreSame(_server.Error, _updater.Error);
            Assert.IsTrue(_updater.HasUpdate);

            _server.Error = null;
            Run(_updater.Download);
            Assert.AreEqual(UpdateStep.Downloaded, _updater.Step);
            Assert.IsNull(_updater.Error);
        }

        [Test]
        public void ManyRemovalsNeedPermission()
        {
            _server.Publish("songs", Enumerable.Range(0, 10).Select(i => ($"{i}.sng", $"song {i}")).ToArray());
            Update();
            _server.Publish("songs", ("0.sng", "song 0"));

            Run(_updater.Check);
            Assert.IsTrue(_updater.NeedsPermission);
            Run(_updater.Download);
            Assert.AreEqual(UpdateStep.Found, _updater.Step);

            _updater.AllowManyRemovals();
            Run(_updater.Download);
            Run(_updater.InstallContent);
            CollectionAssert.AreEqual(new[] { "0.sng" }, SongFiles);
        }

        [Test]
        public void OwnFilesStay()
        {
            Directory.CreateDirectory(Path.Combine(_songs, "A"));
            File.WriteAllText(Path.Combine(_songs, "A", "One.sng"), "my own version");
            File.WriteAllText(Path.Combine(_songs, "Mine.sng"), "mine");

            Update();

            Assert.AreEqual(1, _updater.Update.ContentPlan.Kept.Count);
            Assert.AreEqual("my own version", File.ReadAllText(Path.Combine(_songs, "A", "One.sng")));
            CollectionAssert.AreEqual(new[] { "Mine.sng", "One.sng", "Two.sng" }, SongFiles);
        }

        [Test]
        public void ProtectedSongsFolderIsNeverChanged()
        {
            string list = Path.Combine(_root, "protected.json");
            File.WriteAllText(list, Newtonsoft.Json.JsonConvert.SerializeObject(new { folders = new[] { _songs } }));
            CreateUpdater(protectedFolders: list);

            Run(_updater.Check);

            Assert.IsNotNull(_updater.Update.ContentProtected);
            Assert.IsFalse(_updater.HasUpdate);
            Run(_updater.Download);
            Run(_updater.InstallContent);
            Assert.IsEmpty(Directory.GetFileSystemEntries(_songs));
        }

        [Test]
        public void AccountWithoutSongsGetsTheListOfMissingOnes()
        {
            _server.Downloadable = false;
            File.WriteAllText(Path.Combine(_songs, "One.sng"), "bought");

            Run(_updater.Check);

            Assert.IsFalse(_updater.IncludesSongs);
            Assert.AreEqual(UpdateStep.UpToDate, _updater.Step);
            CollectionAssert.AreEqual(new[] { "A/Two.sng" }, _updater.Update.UnavailableSongs);
        }

        private class FakeServer : IServerClient
        {
            private readonly Dictionary<string, ContentGroup> _groups = new();
            private readonly Dictionary<string, byte[]> _files = new();
            private int _version;

            public GameRelease Game;
            public bool Downloadable = true;
            public Exception Error;
            /// <summary>Downloads wait for this.</summary>
            public TaskCompletionSource<bool> Gate = Open();
            public int Waiting;

            private static TaskCompletionSource<bool> Open()
            {
                var gate = new TaskCompletionSource<bool>();
                gate.SetResult(true);
                return gate;
            }

            public void Publish(string group, params (string Path, string Text)[] files) => _groups[group] = new ContentGroup
            {
                Group = group, Version = "v" + ++_version, Root = "songs", Files = files.Select(Add).ToList(),
            };

            public void PublishGame(string release, params (string Path, string Text)[] files) => Game = new GameRelease
            {
                Platform = Platforms.Current, Version = "0." + release, Release = release,
                PublishedAt = DateTimeOffset.UtcNow, Files = files.Select(Add).ToList(),
            };

            private RemoteFile Add((string Path, string Text) file)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(file.Text);
                using var sha = SHA256.Create();
                string hash = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
                _files[hash] = bytes;
                return new RemoteFile { Path = file.Path, Size = bytes.Length, Sha256 = hash };
            }

            private Task<T> Answer<T>(T answer) => Error != null ? Task.FromException<T>(Error) : Task.FromResult(answer);

            public Task<Account> SignIn(string name, string password, CancellationToken ct) => throw new NotSupportedException();

            public Task<AccountInfo> GetAccount(CancellationToken ct) => throw new NotSupportedException();

            public Task<ServerVersion> GetVersion(string platform, CancellationToken ct) => Answer(new ServerVersion
            {
                Version = "v" + _version,
                Content = _groups.ToDictionary(group => group.Key,
                    group => new GroupVersion { Version = group.Value.Version, Downloadable = Downloadable }),
                Game = new GameVersion { Version = Game.Version, Release = Game.Release, PublishedAt = Game.PublishedAt },
            });

            public Task<ContentGroup> GetContent(string group, string platform, CancellationToken ct)
            {
                _groups[group].Downloadable = Downloadable;
                return Answer(_groups[group]);
            }

            public Task<GameRelease> GetGame(string platform, CancellationToken ct) => Answer(Game);

            public async Task Download(string sha256, long size, string partialFile, IProgress<long> bytesReceived, CancellationToken ct)
            {
                if (Error != null)
                {
                    throw Error;
                }

                Interlocked.Increment(ref Waiting);
                try
                {
                    await Task.WhenAny(Gate.Task, Task.Delay(-1, ct));
                    ct.ThrowIfCancellationRequested();
                    File.WriteAllBytes(partialFile, _files[sha256]);
                }
                finally
                {
                    Interlocked.Decrement(ref Waiting);
                }
            }

            public void Dispose()
            {
            }
        }
    }
}
