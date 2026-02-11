using System.Collections.Concurrent;
using System.Diagnostics;
using Google.FlatBuffers;

namespace VRRecorder.Binary {
    /// <summary>
    /// Pre-allocated pool of FlatBufferBuilder instances.
    /// Prevents runtime memory allocations during recording.
    /// Thread-safe via BlockingCollection — Acquire() blocks if pool is exhausted (back-pressure).
    /// </summary>
    public class ChunkPool {
        private readonly BlockingCollection<FlatBufferBuilder> _available;
        private readonly Stopwatch _blockedStopwatch = new Stopwatch();

        public int PoolSize { get; }
        public int Available => _available.Count;

        /// <summary>
        /// Total time the producer thread spent blocked waiting for a free builder (microseconds).
        /// </summary>
        public double BlockedTimeMicroseconds => _blockedStopwatch.Elapsed.TotalMilliseconds * 1000.0;

        public ChunkPool(int poolSize, int builderCapacity) {
            PoolSize = poolSize;
            _available = new BlockingCollection<FlatBufferBuilder>(poolSize);

            for (int i = 0; i < poolSize; i++) {
                _available.Add(new FlatBufferBuilder(builderCapacity));
            }
        }

        /// <summary>
        /// Acquire a builder from the pool. Blocks if none available (back-pressure).
        /// Call from the producer (main) thread.
        /// </summary>
        public FlatBufferBuilder Acquire() {
            if (_available.Count == 0) {
                UnityEngine.Debug.LogWarning("[ChunkPool] Pool exhausted — main thread is blocking! Consider increasing pool size.");
            }
            _blockedStopwatch.Start();
            var builder = _available.Take();
            _blockedStopwatch.Stop();
            return builder;
        }

        /// <summary>
        /// Return a builder to the pool after the consumer is done writing it.
        /// Call from the consumer (IO) thread.
        /// </summary>
        public void Release(FlatBufferBuilder builder) {
            builder.Clear();
            _available.Add(builder);
        }
    }
}
