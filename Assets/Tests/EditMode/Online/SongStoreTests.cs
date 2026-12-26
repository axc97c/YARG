using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using RockHero.Sync;
using YARG.Core.Song;
using YARG.Online;

namespace YARG.Tests.EditMode.Online
{
    public class SongStoreTests
    {
        private string _folder;
        private Client _client;
        private SongStore _store;
        private long _limit;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "rockhero-songs-" + Guid.NewGuid().ToString("N"));
            _client = new Client();
            _limit = 1000;
            _store = new SongStore(_folder, () => _client, () => _limit);
        }

        [TearDown]
        public void TearDown()
        {
            _store.Want(new FullSong[0]);
            Wait(() => _client.Running == 0);
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, true);
            }
        }

        private static FullSong Song(char name, long size = 100) => new(new string(name, 64), size);

        private static void Wait(Func<bool> condition)
        {
            Assert.IsTrue(SpinWait.SpinUntil(condition, 5000), "It took too long");
        }

        private string Here => Directory.Exists(_folder)
            ? string.Concat(Directory.GetFiles(_folder, "*.sng").Select(file => Path.GetFileName(file)[0]).OrderBy(name => name)) : "";

        [Test]
        public void SongsAreDownloadedInOrder()
        {
            _store.Want(new[] { Song('b'), Song('a'), Song('c') });
            Wait(() => Here == "abc");
            Assert.AreEqual("bac", _client.Order);
            Assert.AreEqual(Path.Combine(_folder, Song('a').Sha256 + ".sng"), _store.Find(Song('a').Sha256));
            Assert.IsNull(_store.Find(Song('x').Sha256));
        }

        [Test]
        public void ChosenSongGoesBeforeTheOneThatIsDownloading()
        {
            _client.Gate = new TaskCompletionSource<bool>();
            _store.Want(new[] { Song('a') });
            Wait(() => _client.Order == "a");
            _store.Want(new[] { Song('b'), Song('a') });
            Wait(() => _client.Order == "ab");
            _client.Gate.SetResult(true);
            Wait(() => Here == "ab");
            Assert.AreEqual("aba", _client.Order);
        }

        [Test]
        public void SameSongIsNotStartedAgain()
        {
            _client.Gate = new TaskCompletionSource<bool>();
            _store.Want(new[] { Song('a'), Song('b') });
            Wait(() => _store.GetReceived(Song('a')) == 1);
            _store.Want(new[] { Song('a'), Song('c') });
            _client.Gate.SetResult(true);
            Wait(() => Here == "ac");
            Assert.AreEqual("ac", _client.Order);
        }

        [Test]
        public void SongThatWasNotPlayedForTheLongestTimeMakesRoom()
        {
            _limit = 300;
            _store.Want(new[] { Song('a'), Song('b'), Song('c') });
            Wait(() => Here == "abc");
            SetPlayed('a', 3);
            SetPlayed('b', 2);
            SetPlayed('c', 1);
            _store.Want(new[] { Song('a') }); // Played again
            _store.Want(new[] { Song('d') });
            Wait(() => Here == "acd");
        }

        [Test]
        public void WantedSongsStayWhateverTheLimitIs()
        {
            _limit = 100;
            File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(_folder).FullName, new string('x', 64) + ".sng"), new byte[100]);
            File.WriteAllBytes(Path.Combine(_folder, new string('y', 64) + ".part"), new byte[100]);
            _store.Want(new[] { Song('a'), Song('b'), Song('c') });
            Wait(() => Here == "abc");
            Assert.IsEmpty(Directory.GetFiles(_folder, "*.part"));
        }

        [Test]
        public void ErrorIsKnownAndGoneWithTheNextTry()
        {
            _client.Error = new SyncException(SyncErrorKind.ServerUnavailable, "No server.");
            _store.Want(new[] { Song('a'), Song('b') });
            Wait(() => _store.GetError(Song('a')) != null);
            Assert.IsNotNull(_store.GetError(Song('b')));
            Assert.AreEqual("a", _client.Order);

            _client.Error = null;
            Wait(() => _client.Running == 0);
            _store.Want(new[] { Song('a') });
            Assert.IsNull(_store.GetError(Song('a')));
            Wait(() => Here == "a");
        }

        [Test]
        public void SongThatIsNotOnTheServerDoesNotStopTheOthers()
        {
            _client.Missing = 'a';
            _store.Want(new[] { Song('a'), Song('b') });
            Wait(() => Here == "b");
            Assert.IsNotNull(_store.GetError(Song('a')));
        }

        [Test]
        public void MusicCanBeReadBeforeAllOfItIsThere()
        {
            _client.Gate = new TaskCompletionSource<bool>();
            _client.Sound = new byte[100_000];
            _client.Sound[70_000] = 5;
            using var music = _store.OpenMusic(Song('a').Sha256, false);
            Assert.IsFalse(music.CanSeek);
            Assert.AreEqual(50_000, music.Read(new byte[50_000], 0, 50_000));
            _client.Gate.SetResult(true);

            var all = new MemoryStream();
            music.CopyTo(all);
            Assert.AreEqual(50_000, all.Length);
            Assert.AreEqual(5, all.ToArray()[20_000]);
        }

        [Test]
        public void ClosingTheMusicEndsAReadAndTheDownload()
        {
            _client.Gate = new TaskCompletionSource<bool>();
            _client.Sound = new byte[100_000];
            var music = _store.OpenMusic(Song('a').Sha256, false);
            music.Read(new byte[80_000], 0, 80_000);
            var read = Task.Run(() => music.Read(new byte[100], 0, 100));
            Assert.IsFalse(read.Wait(50));
            music.Dispose();
            Assert.IsTrue(read.Wait(5000));
            Assert.AreEqual(0, read.Result);
            Wait(() => _client.Running == 0);
        }

        [Test]
        public void WithoutAnyMusicThereIsNoStream()
        {
            _client.Error = new SyncException(SyncErrorKind.ServerUnavailable, "No server.");
            Assert.IsNull(_store.OpenMusic(Song('a').Sha256, false));
            Assert.IsNull(_store.OpenPreview(Song('a').Sha256, false));
        }

        private void SetPlayed(char song, int hoursAgo) =>
            File.SetLastWriteTimeUtc(_store.Find(Song(song).Sha256), DateTime.UtcNow.AddHours(-hoursAgo));

        private sealed class Client : ISongClient
        {
            private int _running;
            private readonly List<char> _order = new();

            public int Running => _running;
            public string Order { get { lock (_order) return string.Concat(_order); } }
            /// <summary>What a download waits for after its first part.</summary>
            public TaskCompletionSource<bool> Gate;
            public Exception Error;
            public char Missing;
            public byte[] Sound = new byte[0];

            public async Task Download(string sha256, long size, string partialFile, IProgress<long> bytesReceived, CancellationToken ct)
            {
                Interlocked.Increment(ref _running);
                try
                {
                    lock (_order)
                    {
                        _order.Add(sha256[0]);
                    }

                    if (Error != null)
                    {
                        throw Error;
                    }

                    if (sha256[0] == Missing)
                    {
                        throw new SyncException(SyncErrorKind.NotAvailable, "Not here.");
                    }

                    File.WriteAllBytes(partialFile, new byte[1]);
                    bytesReceived.Report(1);
                    await PassGate(ct);
                    File.WriteAllBytes(partialFile, new byte[size]);
                }
                finally
                {
                    Interlocked.Decrement(ref _running);
                }
            }

            public async Task CopySound(string sha256, bool preview, bool clean, Stream target, CancellationToken ct)
            {
                Interlocked.Increment(ref _running);
                try
                {
                    if (Error != null)
                    {
                        throw Error;
                    }

                    int first = Math.Min(80_000, Sound.Length);
                    target.Write(Sound, 0, first);
                    await PassGate(ct);
                    target.Write(Sound, first, Sound.Length - first);
                }
                finally
                {
                    Interlocked.Decrement(ref _running);
                }
            }

            private async Task PassGate(CancellationToken ct)
            {
                if (Gate != null)
                {
                    await Task.WhenAny(Gate.Task, Task.Delay(Timeout.Infinite, ct)).ConfigureAwait(false);
                }

                ct.ThrowIfCancellationRequested();
            }

            public void Dispose()
            {
            }
        }
    }
}
