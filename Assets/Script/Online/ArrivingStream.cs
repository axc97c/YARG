using System;
using System.IO;
using System.Threading;

namespace YARG.Online
{
    /// <summary>
    /// Sound that can be read while it is still arriving: one thread writes, another one reads and waits when it is ahead.
    /// It goes forwards only.
    /// </summary>
    public sealed class ArrivingStream : Stream
    {
        private readonly object _lock = new();
        private readonly CancellationTokenSource _closed = new();

        private byte[] _data = new byte[256 * 1024];
        private int _length;
        private int _position;
        private bool _isComplete;

        /// <summary>Cancelled when the reader closes it, so that the rest isn't downloaded.</summary>
        public CancellationToken Closed => _closed.Token;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            lock (_lock)
            {
                if (_length + count > _data.Length)
                {
                    Array.Resize(ref _data, Math.Max(_data.Length * 2, _length + count));
                }

                Array.Copy(buffer, offset, _data, _length, count);
                _length += count;
                Monitor.PulseAll(_lock);
            }
        }

        /// <summary>Call this when nothing more will arrive.</summary>
        public void Complete()
        {
            lock (_lock)
            {
                _isComplete = true;
                Monitor.PulseAll(_lock);
            }
        }

        /// <summary>Waits until this many bytes can be read, or everything there is.</summary>
        /// <returns>False when nothing arrived at all.</returns>
        public bool WaitFor(int count)
        {
            lock (_lock)
            {
                while (_length < count && !_isComplete)
                {
                    Monitor.Wait(_lock);
                }

                return _length > 0;
            }
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            lock (_lock)
            {
                while (_position == _length && !_isComplete)
                {
                    Monitor.Wait(_lock);
                }

                count = Math.Min(count, _length - _position);
                Array.Copy(_data, _position, buffer, offset, count);
                _position += count;
                return count;
            }
        }

        protected override void Dispose(bool disposing)
        {
            _closed.Cancel();
            Complete();
            base.Dispose(disposing);
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
