using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using NUnit.Framework;
using RockHero.Sync;
using YARG.Online;

namespace YARG.Tests.EditMode.Online
{
    public class ServerConnectionTests
    {
        private const string KEY = "rh_0123456789abcdefghijklmnopqrstuvwxyzABCDEFG";

        private string _root;
        private string _saves;
        private string _game;
        private string _songs;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "rockhero-connection-" + Guid.NewGuid().ToString("N"));
            _saves = Path.Combine(_root, "saves");
            _game = Path.Combine(_root, "Game");
            _songs = Directory.CreateDirectory(Path.Combine(_root, "Songs")).FullName;
            ServerConnection.Initialize(_saves, _game, "v1", _root);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_root, true);

        [Test]
        public void CopyWithoutFilesIsNotConnected()
        {
            Assert.IsFalse(ServerConnection.IsConnected);
            Assert.IsNull(ServerConnection.Account);
            Assert.IsNull(ServerConnection.Install);
        }

        [Test]
        public void OwnSaveFolderHasItsOwnAccount()
        {
            Assert.AreEqual(Path.Combine(_saves, "rockhero"), ServerConnection.Folders.ProfileFolder);
            Assert.AreEqual(_saves, ServerConnection.Folders.SaveFolder);
        }

        [Test]
        public void SaveFolderIsAFullPath()
        {
            ServerConnection.Initialize("saves", _game, "v1", _root);

            Assert.AreEqual(Path.GetFullPath("saves"), ServerConnection.Folders.SaveFolder);
        }

        [Test]
        public void NormalCopyUsesTheNormalFolders([Values(null, "", " ")] string dataFolder)
        {
            ServerConnection.Initialize(dataFolder, _game, "v1", _root);

            Assert.AreEqual(CopyFolders.For(null).ProfileFolder, ServerConnection.Folders.ProfileFolder);
        }

        [TestCase("RockHero_Data")]
        [TestCase("RockHero.app/Contents")]
        public void GameFolderHasTheGameInIt(string dataPath) =>
            Assert.AreEqual(_game, ServerConnection.FindGameFolder(Path.Combine(_game, dataPath)));

        [Test]
        public void SaveFolderNextToTheGameIsFound()
        {
            Assert.IsNull(ServerConnection.FindSaveFolder(_game));

            string save = Directory.CreateDirectory(Path.Combine(_root, "Save")).FullName;

            Assert.AreEqual(save, ServerConnection.FindSaveFolder(_game));
            Assert.IsNull(ServerConnection.FindSaveFolder(Path.GetPathRoot(_game)));
        }

        [Test]
        public void InstalledCopyIsConnected()
        {
            Store(_game);

            Assert.IsTrue(ServerConnection.IsConnected);
            Assert.AreEqual("owner", ServerConnection.Account.Name);
            Assert.AreEqual(_songs, ServerConnection.Install.SongsFolder);
        }

        [Test]
        public void FolderMayBeWrittenDifferently()
        {
            Store(_game.ToUpperInvariant().Replace('\\', '/') + "/");

            Assert.IsTrue(ServerConnection.IsConnected);
        }

        [Test]
        public void AnotherGameWithTheSameSavesIsNotConnected()
        {
            Store(Path.Combine(_root, "Other Game"));

            Assert.IsFalse(ServerConnection.IsConnected);
            Assert.IsNull(ServerConnection.Install);
        }

        [Test]
        public void InstallationWithoutAccountIsNotConnected()
        {
            new InstallStore(ServerConnection.Folders.ProfileFolder).Save(new InstallInfo { GameFolder = _game });

            Assert.IsFalse(ServerConnection.IsConnected);
            Assert.IsNotNull(ServerConnection.Install);
        }

        [Test]
        public void SigningInConnectsThisCopyWithoutKeepingThePassword()
        {
            int changes = CountChanges(() => SignIn(_songs));

            Assert.AreEqual(1, changes);
            Assert.AreEqual(KEY, ServerConnection.Account.Key);
            Assert.AreEqual("game", ServerConnection.Account.Access);

            // What a next start reads
            ServerConnection.Initialize(_saves, _game, "v1", _root);
            Assert.AreEqual(KEY, ServerConnection.Account.Key);
            Assert.AreEqual(_game, ServerConnection.Install.GameFolder);
            Assert.AreEqual(_songs, ServerConnection.Install.SongsFolder);
            Assert.IsFalse(ServerConnection.Install.GameUpdatesOnly);
            foreach (string file in Directory.GetFiles(ServerConnection.Folders.ProfileFolder))
            {
                StringAssert.DoesNotContain("test-password", File.ReadAllText(file));
            }
        }

        [Test]
        public void ServerIsToldWhichVersionIsInstalled()
        {
            Assert.AreEqual("Rock Hero v1", SignIn(_songs));

            var store = new InstallStore(ServerConnection.Folders.ProfileFolder);
            var install = store.Load();
            install.GameVersion = "2026.12.28";
            store.Save(install);
            ServerConnection.Initialize(_saves, _game, "v1", _root);

            Assert.AreEqual("Rock Hero 2026.12.28", SignIn(_songs));
        }

        [Test]
        public void SourceOfTheSongsOnlyGetsGameUpdates()
        {
            File.WriteAllText(Path.Combine(_songs, ".rockhero-source"), "");

            SignIn(_songs);

            Assert.IsTrue(ServerConnection.Install.GameUpdatesOnly);
        }

        [Test]
        public void SigningInAgainKeepsTheInstallation()
        {
            Store(_game);
            var store = new InstallStore(ServerConnection.Folders.ProfileFolder);
            var install = store.Load();
            install.GameRelease = "a81c";
            store.Save(install);
            ServerConnection.SignOut();

            SignIn(Directory.CreateDirectory(Path.Combine(_root, "Other Songs")).FullName);

            Assert.AreEqual("a81c", ServerConnection.Install.GameRelease);
            Assert.AreEqual(_songs, ServerConnection.Install.SongsFolder);
        }

        [Test]
        public void SongsFolderOfTheSettingsIsUsedAfterMovingIt([Values] bool isSource)
        {
            Store(_game);
            var store = new InstallStore(ServerConnection.Folders.ProfileFolder);
            var install = store.Load();
            install.GameRelease = "a81c";
            install.ContentVersions["songs"] = "b92d";
            store.Save(install);
            string moved = Directory.CreateDirectory(Path.Combine(_root, "Other Songs")).FullName;
            if (isSource)
            {
                File.WriteAllText(Path.Combine(moved, ".rockhero-source"), "");
            }

            Assert.IsTrue(ServerConnection.FollowSongsFolder(new[] { "", moved }));

            Assert.AreEqual(moved, ServerConnection.Install.SongsFolder);
            Assert.AreEqual(moved, store.Load().SongsFolder);
            Assert.AreEqual("a81c", ServerConnection.Install.GameRelease);
            Assert.IsEmpty(ServerConnection.Install.ContentVersions);
            Assert.AreEqual(isSource, ServerConnection.Install.GameUpdatesOnly);
        }

        [Test]
        public void SongsFolderInTheSettingsStaysEvenWhenItsDriveIsAway([Values] bool isAway)
        {
            Store(_game);
            string other = Directory.CreateDirectory(Path.Combine(_root, "Other Songs")).FullName;
            if (isAway)
            {
                Directory.Delete(_songs);
            }

            Assert.IsTrue(ServerConnection.FollowSongsFolder(new[] { other, _songs.Replace('\\', '/') + "/" }));

            Assert.AreEqual(_songs, ServerConnection.Install.SongsFolder);
        }

        [Test]
        public void WithoutASongsFolderInTheSettingsNothingChanges()
        {
            Store(_game);

            Assert.IsFalse(ServerConnection.FollowSongsFolder(new[] { "", Path.Combine(_root, "Missing") }));

            Assert.AreEqual(_songs, ServerConnection.Install.SongsFolder);
        }

        [Test]
        public void AnotherInstalledGameIsNotReplaced()
        {
            string other = Directory.CreateDirectory(Path.Combine(_root, "Other Game")).FullName;
            Store(other);

            Assert.AreEqual(other, ServerConnection.OtherGame);
            Assert.ThrowsAsync<InvalidOperationException>(() =>
                ServerConnection.SignIn("http://localhost:1", "friend", "test-password", _songs));
            Assert.AreEqual(other, new InstallStore(ServerConnection.Folders.ProfileFolder).Load().GameFolder);

            Directory.Delete(other);
            Assert.IsNull(ServerConnection.OtherGame);
            SignIn(_songs);
            Assert.AreEqual(_game, ServerConnection.Install.GameFolder);
        }

        [Test]
        public void SigningOutForgetsOnlyTheAccount()
        {
            Store(_game);

            int changes = CountChanges(ServerConnection.SignOut);

            Assert.AreEqual(1, changes);
            Assert.IsFalse(ServerConnection.IsConnected);
            Assert.IsNotNull(ServerConnection.Install);
            Assert.IsFalse(File.Exists(Path.Combine(ServerConnection.Folders.ProfileFolder, "account.json")));
        }

        [Test]
        public void FirstExistingSongsFolderIsUsed()
        {
            string missing = Path.Combine(_root, "Missing");

            Assert.AreEqual(_songs, ServerConnection.FindSongsFolder(new[] { "", missing, _songs, _root }));
            Assert.IsNull(ServerConnection.FindSongsFolder(new[] { "", missing }));
        }

        private void Store(string gameFolder)
        {
            string profile = ServerConnection.Folders.ProfileFolder;
            new AccountStore(profile).Save(new Account
            {
                Server = "https://rockhero.test", Name = "owner", Access = "full", Key = KEY,
            });
            new InstallStore(profile).Save(new InstallInfo { GameFolder = gameFolder, SongsFolder = _songs });
        }

        private static int CountChanges(Action action)
        {
            int changes = 0;
            void Count() => changes++;
            ServerConnection.Changed += Count;
            try
            {
                action();
            }
            finally
            {
                ServerConnection.Changed -= Count;
            }

            return changes;
        }

        /// <summary>Against a server that accepts everybody. On another thread, since the test blocks this one.</summary>
        /// <returns>What the server was told about the app.</returns>
        private static string SignIn(string songsFolder)
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            string address = $"http://localhost:{((IPEndPoint) probe.LocalEndpoint).Port}";
            probe.Stop();

            using var listener = new HttpListener();
            listener.Prefixes.Add(address + "/");
            listener.Start();
            var answering = Task.Run(() =>
            {
                var context = listener.GetContext();
                byte[] body = Encoding.UTF8.GetBytes(
                    $"{{ \"key\": \"{KEY}\", \"account\": {{ \"name\": \"Friend\", \"access\": \"game\" }} }}");
                context.Response.ContentType = "application/json";
                context.Response.OutputStream.Write(body, 0, body.Length);
                context.Response.Close();
                return context.Request.Headers["X-Device-App"];
            });

            Task.Run(() => ServerConnection.SignIn(address, "friend", "test-password", songsFolder)).GetAwaiter().GetResult();
            return answering.Result;
        }
    }
}
