using System;
using System.Buffers;

namespace VRRecorder.Binary {
    /// <summary>
    /// Simple wrapper around ArrayPool for I/O read buffers.
    /// Avoids dynamic allocation during streaming.
    /// </summary>
    public class ReadBufferPool {
        private readonly ArrayPool<byte> _pool;

        public ReadBufferPool() {
            _pool = ArrayPool<byte>.Shared;
        }

        /// <summary>
        /// Rent a buffer of at least the given size.
        /// The returned buffer may be larger than requested.
        /// </summary>
        public byte[] Acquire(int minimumSize) {
            return _pool.Rent(minimumSize);
        }

        /// <summary>
        /// Return a buffer to the pool.
        /// </summary>
        public void Release(byte[] buffer) {
            if (buffer != null) {
                _pool.Return(buffer);
            }
        }
    }
}
