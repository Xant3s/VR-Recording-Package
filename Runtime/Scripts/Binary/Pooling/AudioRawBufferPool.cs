using System.Collections.Concurrent;
using System.Threading;

namespace VRRecorder.Binary {
    /// <summary>
    /// Thread-safe object pool for re-using byte arrays for audio chunks.
    /// To support chunks of varying sizes, the underlying arrays are large (128KB by default).
    /// </summary>
    public class AudioRawBufferPool {
        private readonly ConcurrentQueue<StreamingRecordingReader.AudioChunkData> pool;
        private readonly int maxBuffers;
        private readonly int bufferSize;
        private int poolMisses;
        public int PoolMisses => poolMisses;

        public AudioRawBufferPool(int maxBuffers, int bufferSize = 1024 * 128) {
            pool = new ConcurrentQueue<StreamingRecordingReader.AudioChunkData>();
            this.maxBuffers = maxBuffers;
            this.bufferSize = bufferSize;

            for(var i = 0; i < maxBuffers; i++) {
                pool.Enqueue(new StreamingRecordingReader.AudioChunkData {
                    buffer = new byte[bufferSize],
                    length = 0
                });
            }
        }

        public StreamingRecordingReader.AudioChunkData Acquire(int requiredSize) {
            if(pool.TryDequeue(out var buffer)) {
                if(buffer.buffer.Length < requiredSize) {
                    buffer.buffer = new byte[requiredSize]; // Expand if unexpectedly large
                }

                return buffer;
            }

            // Pool exhausted, allocate new
            Interlocked.Increment(ref poolMisses);
            return new StreamingRecordingReader.AudioChunkData {
                buffer = new byte[requiredSize < bufferSize ? bufferSize : requiredSize],
                length = 0
            };
        }

        public void Release(StreamingRecordingReader.AudioChunkData buffer) {
            if(pool.Count < maxBuffers) {
                pool.Enqueue(buffer);
            }
        }
    }
}