using System.Collections.Concurrent;
using System.Threading;

namespace VRRecorder.Binary {
    /// <summary>
    /// Pool of DecodedFrameBatch instances. Non-blocking: if pool is empty, creates a new batch.
    /// Used by the streaming reader to avoid dynamic allocation during steady-state playback.
    /// </summary>
    public class FrameBatchPool {
        private readonly ConcurrentQueue<ReplayFrameBatch> available = new();
        private readonly int framesPerBatch;
        private int poolMisses;
        public int PoolMisses => poolMisses;

        public FrameBatchPool(int initialSize, int framesPerBatch) {
            this.framesPerBatch = framesPerBatch;
            for(var i = 0; i < initialSize; i++) {
                available.Enqueue(new ReplayFrameBatch(framesPerBatch));
            }
        }

        /// <summary>
        /// Acquire a batch from the pool. Creates a new one if pool is empty.
        /// </summary>
        public ReplayFrameBatch Acquire() {
            if(available.TryDequeue(out var batch)) {
                return batch;
            }

            Interlocked.Increment(ref poolMisses);
            return new ReplayFrameBatch(framesPerBatch);
        }

        /// <summary>
        /// Return a batch to the pool for reuse.
        /// </summary>
        public void Release(ReplayFrameBatch batch) {
            batch.Clear();
            available.Enqueue(batch);
        }
    }
}