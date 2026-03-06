using System.Collections.Concurrent;

namespace VRRecorder.Binary {
    /// <summary>
    /// Thread-safe object pool for re-using byte arrays for audio chunks.
    /// To support chunks of varying sizes, the underlying arrays are large (128KB by default).
    /// </summary>
    public class AudioRawBufferPool {
        private readonly ConcurrentQueue<StreamingRecordingReader.AudioChunkData> _pool;
        private readonly int _maxBuffers;
        private readonly int _bufferSize;

        public AudioRawBufferPool(int maxBuffers, int bufferSize = 1024 * 128) {
            _pool = new ConcurrentQueue<StreamingRecordingReader.AudioChunkData>();
            _maxBuffers = maxBuffers;
            _bufferSize = bufferSize;
            
            for (var i = 0; i < maxBuffers; i++) {
                _pool.Enqueue(new StreamingRecordingReader.AudioChunkData {
                    Buffer = new byte[bufferSize],
                    Length = 0
                });
            }
        }

        public StreamingRecordingReader.AudioChunkData Acquire(int requiredSize) {
            if (_pool.TryDequeue(out var buffer)) {
                if (buffer.Buffer.Length < requiredSize) {
                    buffer.Buffer = new byte[requiredSize]; // Expand if unexpectedly large
                }
                return buffer;
            }
            // Pool exhausted, allocate new
            return new StreamingRecordingReader.AudioChunkData {
                Buffer = new byte[requiredSize < _bufferSize ? _bufferSize : requiredSize],
                Length = 0
            };
        }

        public void Release(StreamingRecordingReader.AudioChunkData buffer) {
            if (_pool.Count < _maxBuffers) {
                _pool.Enqueue(buffer);
            }
        }
    }
}
