using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using UnityEngine;

namespace VRRecorder.AudioRecording {
    /// <summary>
    /// A blocking stream that allows byte arrays to be pushed in sequentially
    /// and read out as a standard System.IO.Stream.
    /// Used to feed streaming Ogg chunks into Concentus.
    /// </summary>
    public class PushableStream : Stream {
        private readonly ConcurrentQueue<byte[]> _chunks = new();
        private byte[] _currentChunk;
        private int _chunkPos;
        private readonly AutoResetEvent _dataAvailable = new(false);
        private volatile bool _closed;
        private long _totalBytesRead;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _totalBytesRead; 
        public override long Position {
            get => _totalBytesRead;
            set => throw new NotSupportedException();
        }

        public void PushChunk(byte[] chunkBuffer, int length) {
            byte[] copy = new byte[length];
            Buffer.BlockCopy(chunkBuffer, 0, copy, 0, length);
            _chunks.Enqueue(copy);
            _dataAvailable.Set();
        }

        public void Complete() {
            _closed = true;
            _dataAvailable.Set();
        }

        public override int Read(byte[] buffer, int offset, int count) {
            int totalRead = 0;
            while (totalRead < count) {
                if (_currentChunk == null || _chunkPos >= _currentChunk.Length) {
                    if (!_chunks.TryDequeue(out _currentChunk)) {
                        if (_closed) return totalRead;
                        // Block until data is pushed or stream closed
                        // Debug.Log($"[PushableStream] Blocking for {count - totalRead} more bytes...");
                        _dataAvailable.WaitOne();
                        // Debug.Log($"[PushableStream] Unblocked.");
                        continue;
                    }
                    _chunkPos = 0;
                }

                int toCopy = Math.Min(count - totalRead, _currentChunk.Length - _chunkPos);
                Buffer.BlockCopy(_currentChunk, _chunkPos, buffer, offset + totalRead, toCopy);
                _chunkPos += toCopy;
                totalRead += toCopy;
                _totalBytesRead += toCopy;
            }
            if (count > 0 && totalRead > 0) {
                // Debug.Log($"[PushableStream] Read {totalRead} bytes. Total Pos: {_totalBytesRead}");
            } else if (count > 0 && totalRead == 0 && _closed) {
                Debug.Log($"[PushableStream] Read returned 0 (EOF) at pos {_totalBytesRead}");
            }
            return totalRead;
        }

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing) {
            Complete();
            _dataAvailable.Dispose();
            base.Dispose(disposing);
        }
    }
}
