using System;
using System.Collections.Generic;
using System.Linq;
using RockHero.Sync;

namespace YARG.Online
{
    /// <summary>
    /// Turns the reports of one or two downloads after each other, the content and the game, into one bar with a speed.
    /// The reports come from any thread, and the page looks whenever it wants to.
    /// </summary>
    public class DownloadMeter : IProgress<SyncProgress>
    {
        private const double WINDOW = 10;
        private const double SHORTEST_MEASUREMENT = 2;

        private readonly object _lock = new();
        private readonly Func<double> _clock;
        private readonly Queue<(double Time, long Bytes)> _samples = new();

        private SyncProgress _last = new();
        private long _finished;
        private long _part;
        private long _later;

        /// <param name="clock">Gives the time in seconds.</param>
        public DownloadMeter(Func<double> clock) => _clock = clock;

        /// <param name="firstPart">What will be downloaded first, in bytes.</param>
        /// <param name="secondPart">What will be downloaded after <see cref="NextPart"/>.</param>
        public void Begin(long firstPart, long secondPart)
        {
            lock (_lock)
            {
                (_finished, _part, _later, _last) = (0, firstPart, secondPart, new SyncProgress());
                _samples.Clear();
            }
        }

        public void NextPart()
        {
            lock (_lock)
            {
                (_finished, _part, _later, _last) = (_finished + _part, _later, 0, new SyncProgress());
                _samples.Clear();
            }
        }

        public void Report(SyncProgress value)
        {
            lock (_lock)
            {
                _last = value;
                if (value.Stage != SyncStage.Downloading)
                {
                    return;
                }

                if (value.BytesTotal > 0)
                {
                    // Includes what an earlier try left behind, just like the bytes that are done
                    _part = value.BytesTotal;
                }

                if (_samples.Count > 0 && value.BytesDone < _samples.Last().Bytes)
                {
                    // A file had to start over
                    _samples.Clear();
                }

                double now = _clock();
                _samples.Enqueue((now, value.BytesDone));
                while (now - _samples.Peek().Time > WINDOW)
                {
                    _samples.Dequeue();
                }
            }
        }

        public DownloadStatus GetStatus()
        {
            lock (_lock)
            {
                bool isDownloading = _last.Stage == SyncStage.Downloading;
                long total = _finished + _part + _later;
                long done = Math.Min(_finished + (isDownloading ? _last.BytesDone : 0), total);
                double seconds = _samples.Count > 0 ? _clock() - _samples.Peek().Time : 0;
                double speed = isDownloading && !_last.WaitingForServer && seconds >= SHORTEST_MEASUREMENT
                    ? (_last.BytesDone - _samples.Peek().Bytes) / seconds
                    : 0;
                return new DownloadStatus(_last, done, total, speed);
            }
        }
    }

    public readonly struct DownloadStatus
    {
        /// <summary>The last report, with the files that are done.</summary>
        public readonly SyncProgress Report;
        public readonly long Done;
        public readonly long Total;
        /// <summary>In bytes per second; 0 if it isn't known.</summary>
        public readonly double Speed;

        public DownloadStatus(SyncProgress report, long done, long total, double speed) =>
            (Report, Done, Total, Speed) = (report, done, total, speed);

        /// <summary>From 0 to 1: of the bytes, or of the files while they are compared or put in place.</summary>
        public float Share => Report.Stage == SyncStage.Downloading
            ? Total > 0 ? (float) ((double) Done / Total) : 0f
            : Report.FilesTotal > 0 ? (float) Report.FilesDone / Report.FilesTotal : 0f;

        /// <summary>Null if it isn't known.</summary>
        public TimeSpan? TimeLeft => Speed > 0 ? TimeSpan.FromSeconds((Total - Done) / Speed) : null;
    }
}
