using System.Collections.Concurrent;
using System.Threading;
using Google.FlatBuffers;

namespace VRRecorder.Binary {
    /// <summary>
    /// Pool of FlatBufferBuilder instances.
    /// Prevents runtime memory allocations during recording.
    /// Non-blocking: if pool is empty, creates a new builder.
    /// </summary>
    public class FrameBufferBuilderPool {
        private readonly ConcurrentQueue<FlatBufferBuilder> available = new();
        private readonly int builderCapacity;
        private int poolMisses;
        public int PoolMisses => poolMisses;

        public FrameBufferBuilderPool(int poolSize, int builderCapacity) {
            this.builderCapacity = builderCapacity;

            for(var i = 0; i < poolSize; i++) {
                available.Enqueue(new FlatBufferBuilder(builderCapacity));
            }
        }

        /// <summary>
        /// Acquire a builder from the pool. Creates a new one if pool is empty.
        /// </summary>
        public FlatBufferBuilder Acquire() {
            if(available.TryDequeue(out var builder)) {
                return builder;
            }

            Interlocked.Increment(ref poolMisses);
            return new FlatBufferBuilder(builderCapacity);
        }

        /// <summary>
        /// Return a builder to the pool after the consumer is done writing it.
        /// </summary>
        public void Release(FlatBufferBuilder builder) {
            builder.Clear();
            available.Enqueue(builder);
        }
    }
}