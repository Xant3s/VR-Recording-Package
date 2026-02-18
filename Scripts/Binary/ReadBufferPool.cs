using System.Collections.Concurrent;

namespace VRRecorder.Binary {
    /// <summary>
    /// Pre-allocated pool of byte[] buffers for reading binary chunks from disk.
    /// Mirrors ChunkPool but for read operations. Thread-safe via BlockingCollection.
    /// Acquire() blocks if pool is exhausted (back-pressure on producer thread).
    /// </summary>
    public class ReadBufferPool {
        private readonly BlockingCollection<byte[]> _available;
        private readonly int _bufferCapacity;
        public int PoolSize { get; }
        public int Available => _available.Count;

        public ReadBufferPool(int poolSize, int bufferCapacity) {
            PoolSize = poolSize;
            _bufferCapacity = bufferCapacity;
            _available = new BlockingCollection<byte[]>(poolSize);
            for (int i = 0; i < poolSize; i++) {
                _available.Add(new byte[bufferCapacity]);
            }
        }

        /// <summary>
        /// Acquire a buffer from the pool. Blocks if none available (back-pressure).
        /// If the requested size exceeds pool buffer capacity, allocates a fresh one
        /// (the oversized buffer will be discarded on Release, not returned to pool).
        /// </summary>
        public byte[] Acquire(int requiredSize) {
            if (requiredSize > _bufferCapacity) {
                return new byte[requiredSize];
            }
            var buf = _available.Take();
            return buf;
        }

        /// <summary>
        /// Return a buffer to the pool. Oversized buffers are discarded (GC'd).
        /// </summary>
        public void Release(byte[] buffer) {
            if (buffer != null && buffer.Length == _bufferCapacity) {
                _available.Add(buffer);
            }
            // else: oversized or null, let GC collect
        }
    }
}
