using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RockHero.Sync;
using YARG.Core.Logging;
using YARG.Core.Song;

namespace YARG.Online
{
    /// <summary>
    /// The full versions of light songs. Downloads the ones that are about to be played, one at a time, and keeps them in a
    /// folder with a maximum size, from which the one that wasn't played for the longest time goes first. Previews and menu
    /// music come from the server and aren't kept. Can be used from any thread.
    /// </summary>
    public sealed class SongStore : IFullSongs
    {
        private const string FULL = ".sng";
        private const string PARTIAL = ".part";
        /// <summary>About four seconds of music, so that it doesn't stop again right after it started.</summary>
        private const int MUSIC_START = 64 * 1024;
        private static readonly TimeSpan PreviewTimeout = TimeSpan.FromSeconds(10);

        private readonly string _folder;
        private readonly Func<ISongClient> _getClient;
        private readonly Func<long> _getLimit;

        private readonly object _lock = new();
        private readonly Dictionary<string, Exception> _errors = new();
        private List<FullSong> _wanted = new();
        private FullSong? _current;
        private CancellationTokenSource _cancel;
        private CancellationTokenSource _preview;
        private long _received;

        /// <param name="getClient">Gets the client to use. It stays the caller's.</param>
        /// <param name="getLimit">Gets how many bytes the songs may take.</param>
        public SongStore(string folder, Func<ISongClient> getClient, Func<long> getLimit)
        {
            _folder = folder;
            _getClient = getClient;
            _getLimit = getLimit;
        }

        public string Find(string sha256)
        {
            string path = GetPath(sha256, FULL);
            return File.Exists(path) ? path : null;
        }

        public bool Has(FullSong song) => File.Exists(GetPath(song.Sha256, FULL));

        /// <summary>
        /// Downloads these songs in this order, instead of what was wanted before. They all stay until the next call.
        /// </summary>
        /// <param name="songs">First the one that is being played.</param>
        public void Want(IEnumerable<FullSong> songs)
        {
            lock (_lock)
            {
                _wanted = songs.ToList();
                _errors.Clear();
                if (_wanted.Count > 0 && Has(_wanted[0]))
                {
                    MarkPlayed(_wanted[0]);
                }

                var next = GetNext();
                if (_current != null)
                {
                    // The part that is there is used when its turn comes again
                    if (next?.Sha256 != _current.Value.Sha256)
                    {
                        _cancel.Cancel();
                    }
                }
                else if (next != null)
                {
                    _current = next;
                    _cancel = new CancellationTokenSource();
                    Task.Run(DownloadAll);
                }
            }
        }

        /// <summary>Whether this is the song that <see cref="Want"/> was last called for, and it can still come.</summary>
        public bool IsFirst(FullSong song)
        {
            lock (_lock)
            {
                return _wanted.Count > 0 && _wanted[0].Sha256 == song.Sha256 && !_errors.ContainsKey(song.Sha256);
            }
        }

        /// <summary>Why a wanted song isn't coming; null while it still can.</summary>
        public Exception GetError(FullSong song)
        {
            lock (_lock)
            {
                return _errors.GetValueOrDefault(song.Sha256);
            }
        }

        /// <summary>How many bytes of a song have arrived; 0 while it isn't its turn.</summary>
        public long GetReceived(FullSong song)
        {
            lock (_lock)
            {
                return _current?.Sha256 == song.Sha256 ? _received : 0;
            }
        }

        public Stream OpenPreview(string sha256, bool clean)
        {
            // Only the last one is still of interest
            var cancel = new CancellationTokenSource(PreviewTimeout);
            Interlocked.Exchange(ref _preview, cancel)?.Cancel();
            var sound = new MemoryStream();
            try
            {
                _getClient().CopySound(sha256, true, clean, sound, cancel.Token).GetAwaiter().GetResult();
                sound.Position = 0;
                return sound;
            }
            catch (Exception e)
            {
                LogSoundError(e);
                return null;
            }
        }

        /// <summary>The whole song for the menu music; null if that doesn't work. Can be played while it arrives.</summary>
        public Stream OpenMusic(string sha256, bool clean)
        {
            var sound = new ArrivingStream();
            Task.Run(async () =>
            {
                try
                {
                    await _getClient().CopySound(sha256, false, clean, sound, sound.Closed);
                }
                catch (Exception e)
                {
                    LogSoundError(e);
                }
                finally
                {
                    sound.Complete();
                }
            });

            if (sound.WaitFor(MUSIC_START))
            {
                return sound;
            }

            sound.Dispose();
            return null;
        }

        private static void LogSoundError(Exception e)
        {
            if (e is not OperationCanceledException)
            {
                YargLogger.LogFormatWarning("No sound from the server: {0}", e.Message);
            }
        }

        private async Task DownloadAll()
        {
            while (true)
            {
                FullSong song;
                CancellationToken ct;
                lock (_lock)
                {
                    _current = GetNext();
                    _received = 0;
                    if (_current == null)
                    {
                        return;
                    }

                    song = _current.Value;
                    _cancel = new CancellationTokenSource();
                    ct = _cancel.Token;
                }

                try
                {
                    Directory.CreateDirectory(_folder);
                    MakeRoom(song);
                    string partial = GetPath(song.Sha256, PARTIAL);
                    await _getClient().Download(song.Sha256, song.Size, partial, new Receiver(this), ct);
                    File.Move(partial, GetPath(song.Sha256, FULL));
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                }
                catch (Exception e)
                {
                    YargLogger.LogFormatWarning("A song can't be downloaded: {0}", e.Message);
                    lock (_lock)
                    {
                        // Unless it is about this song only, the others would fail in the same way
                        bool isOnlyThis = e is SyncException { Kind: SyncErrorKind.NotAvailable or SyncErrorKind.FileFailed };
                        foreach (var failed in isOnlyThis ? new List<FullSong> { song } : _wanted)
                        {
                            _errors[failed.Sha256] = e;
                        }
                    }
                }
            }
        }

        private FullSong? GetNext()
        {
            foreach (var song in _wanted)
            {
                if (!_errors.ContainsKey(song.Sha256) && !Has(song))
                {
                    return song;
                }
            }

            return null;
        }

        /// <summary>Removes songs until this one fits, except the wanted ones.</summary>
        private void MakeRoom(FullSong song)
        {
            HashSet<string> wanted;
            lock (_lock)
            {
                wanted = _wanted.Select(other => other.Sha256).ToHashSet();
            }

            var files = new DirectoryInfo(_folder).GetFiles();
            long size = song.Size + files.Where(file => file.Extension == FULL).Sum(file => file.Length);
            foreach (var file in files.Where(file => !wanted.Contains(Path.GetFileNameWithoutExtension(file.Name)))
                .OrderBy(file => file.Extension == FULL).ThenBy(file => file.LastWriteTimeUtc))
            {
                if (file.Extension == FULL && size <= _getLimit())
                {
                    return;
                }

                try
                {
                    long length = file.Extension == FULL ? file.Length : 0;
                    file.Delete();
                    size -= length;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // Still open. It goes the next time
                }
            }
        }

        private void MarkPlayed(FullSong song)
        {
            try
            {
                File.SetLastWriteTimeUtc(GetPath(song.Sha256, FULL), DateTime.UtcNow);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Being played right now. Then it was marked before
            }
        }

        private string GetPath(string sha256, string extension) => Path.Combine(_folder, sha256 + extension);

        private sealed class Receiver : IProgress<long>
        {
            private readonly SongStore _store;

            public Receiver(SongStore store)
            {
                _store = store;
            }

            public void Report(long value)
            {
                lock (_store._lock)
                {
                    _store._received = value;
                }
            }
        }
    }
}
