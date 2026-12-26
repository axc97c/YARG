using System;
using System.IO;
using ManagedBass;

namespace YARG.Audio.BASS
{
    public class BassStreamProcedures : FileProcedures
    {
        private readonly Stream _stream;
        private readonly long _start;
        private readonly long _length;

        // BASS (with BassFlags.AsyncFile) may call these procedures from different threads, but the
        // streams behind them (e.g. SngFileStream) are not thread-safe and free native buffers on close.
        // Serialise every call and ignore reads/seeks after close to avoid native memory corruption.
        private readonly object _lock = new();
        private bool _closed;

        public BassStreamProcedures(Stream stream)
        {
            _stream = stream;
            if (stream.CanSeek)
            {
                _start = stream.Position;
                _length = stream.Length - _start;
            }

            Close = (IntPtr) =>
            {
                if (!_stream.CanSeek)
                {
                    // Ends a read that waits for more to arrive, and that has the lock
                    _stream.Close();
                }

                lock (_lock)
                {
                    if (_closed) return;
                    _closed = true;
                    _stream.Close();
                }
            };
            Length = (IntPtr) => _length;
            Read = (IntPtr Buffer, int Length, IntPtr User) =>
            {
                lock (_lock)
                {
                    if (_closed) return 0;
                    try
                    {
                        unsafe
                        {
                            return _stream.Read(new Span<byte>((byte*) Buffer, Length));
                        }
                    }
                    catch
                    {
                        return 0;
                    }
                }
            };

            Seek = (long Offset, IntPtr User) =>
            {
                lock (_lock)
                {
                    if (_closed) return false;
                    try
                    {
                        _stream.Seek(Offset + _start, SeekOrigin.Begin);
                        return true;
                    }
                    catch
                    {
                        return false;
                    }
                }
            };
        }
    }
}
