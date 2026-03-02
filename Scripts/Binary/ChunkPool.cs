using System.Collections.Concurrent;
using Google.FlatBuffers;

namespace VRRecorder.Binary {
    /// <summary>
    /// Pool of FlatBufferBuilder instances.
    /// Prevents runtime memory allocations during recording.
    /// Non-blocking: if pool is empty, creates a new builder.
    /// </summary>
    public class ChunkPool {
        private readonly ConcurrentBag<FlatBufferBuilder> _available = new();
        private readonly int _builderCapacity;
        public int PoolSize { get; }
        public int Available => _available.Count;

        public ChunkPool(int poolSize, int builderCapacity) {
            PoolSize = poolSize;
            _builderCapacity = builderCapacity;

            for (int i = 0; i < poolSize; i++) {
                _available.Add(new FlatBufferBuilder(builderCapacity));
            }
        }

        /// <summary>
        /// Acquire a builder from the pool. Creates a new one if pool is empty.
        /// </summary>
        public FlatBufferBuilder Acquire() {
            if (_available.TryTake(out var builder)) {
                return builder;
            }
            return new FlatBufferBuilder(_builderCapacity);
        }

        /// <summary>
        /// Return a builder to the pool after the consumer is done writing it.
        /// </summary>
        public void Release(FlatBufferBuilder builder) {
            builder.Clear();
            _available.Add(builder);
        }
    }
}
