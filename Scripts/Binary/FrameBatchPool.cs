using System.Collections.Concurrent;

namespace VRRecorder.Binary {
    /// <summary>
    /// Pool of DecodedFrameBatch instances. Non-blocking: if pool is empty, creates a new batch.
    /// Used by the streaming reader to avoid dynamic allocation during steady-state playback.
    /// </summary>
    public class FrameBatchPool {
        private readonly ConcurrentBag<ReplayFrameBatch> _available = new();
        private readonly int _framesPerBatch;

        public FrameBatchPool(int initialSize, int framesPerBatch) {
            _framesPerBatch = framesPerBatch;
            for (int i = 0; i < initialSize; i++) {
                _available.Add(new ReplayFrameBatch(framesPerBatch));
            }
        }

        /// <summary>
        /// Acquire a batch from the pool. Creates a new one if pool is empty.
        /// </summary>
        public ReplayFrameBatch Acquire() {
            if (_available.TryTake(out var batch)) {
                return batch;
            }
            return new ReplayFrameBatch(_framesPerBatch);
        }

        /// <summary>
        /// Return a batch to the pool for reuse.
        /// </summary>
        public void Release(ReplayFrameBatch batch) {
            batch.Clear();
            _available.Add(batch);
        }
    }
}
