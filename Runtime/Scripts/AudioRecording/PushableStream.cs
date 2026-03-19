using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;

namespace VRRecorder.AudioRecording {
    /// <summary>
    /// A blocking stream that allows byte arrays to be pushed in sequentially
    /// and read out as a standard System.IO.Stream.
    /// Used to feed streaming Ogg chunks into Concentus.
    /// Uses ArrayPool to avoid per-chunk allocations during replay feeding.
    /// </summary>
    public class PushableStream : Stream {
        private readonly struct PooledChunk {
            public readonly byte[] data;
            public readonly int length;
            public PooledChunk(byte[] data, int length) {
                this.data = data;
                this.length = length;
            }
        }

        private readonly ConcurrentQueue<PooledChunk> chunks = new();
        private PooledChunk currentChunk;
        private int chunkPos;
        private readonly AutoResetEvent dataAvailable = new(false);
        private volatile bool closed;
        private long totalBytesRead;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => totalBytesRead;

        public override long Position {
            get => totalBytesRead;
            set => throw new NotSupportedException();
        }

        public void PushChunk(byte[] chunkBuffer, int length) {
            if(closed) return;
            var rented = ArrayPool<byte>.Shared.Rent(length);
            Buffer.BlockCopy(chunkBuffer, 0, rented, 0, length);
            chunks.Enqueue(new PooledChunk(rented, length));
            dataAvailable.Set();
        }

        public void Complete() {
            closed = true;
            dataAvailable.Set();
        }

        public override int Read(byte[] buffer, int offset, int count) {
            var totalRead = 0;
            while(totalRead < count) {
                if(currentChunk.data == null || chunkPos >= currentChunk.length) {
                    // Return the previous chunk to the pool if it exists
                    if(currentChunk.data != null) {
                        ArrayPool<byte>.Shared.Return(currentChunk.data);
                        currentChunk = default;
                    }

                    if(!chunks.TryDequeue(out currentChunk)) {
                        if(closed) return totalRead;
                        // Block until data is pushed or stream closed
                        dataAvailable.WaitOne();
                        continue;
                    }

                    chunkPos = 0;
                }

                var toCopy = Math.Min(count - totalRead, currentChunk.length - chunkPos);
                Buffer.BlockCopy(currentChunk.data, chunkPos, buffer, offset + totalRead, toCopy);
                chunkPos += toCopy;
                totalRead += toCopy;
                totalBytesRead += toCopy;
            }

            return totalRead;
        }

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing) {
            Complete();
            dataAvailable.Dispose();

            if(currentChunk.data != null) {
                ArrayPool<byte>.Shared.Return(currentChunk.data);
                currentChunk = default;
            }

            while(chunks.TryDequeue(out var chunk)) {
                ArrayPool<byte>.Shared.Return(chunk.data);
            }

            base.Dispose(disposing);
        }
    }
}