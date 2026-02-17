using System.Collections.Concurrent;
using System.Collections.Generic;
using VRRecorder.Core;

namespace VRRecorder.Binary {
    /// <summary>
    /// Sparse frame storage with sliding window eviction.
    /// Thread-safe: ConcurrentDictionary for frame storage, lock for chunk tracking.
    /// Background thread calls LoadBatch; main thread calls Evict and the indexer.
    /// </summary>
    public class FrameWindow {
        private readonly ConcurrentDictionary<int, Frame> _frames = new();
        private readonly HashSet<int> _loadedChunkIndices = new();
        private readonly object _chunkLock = new();

        private volatile int _windowCenter;
        private readonly int _behindFrames;
        private readonly int _aheadFrames;
        private int _totalFrameCount;

        /// <summary>
        /// Creates a FrameWindow with the given behind/ahead sizes.
        /// </summary>
        /// <param name="behindFrames">Number of frames to keep behind the center (default 1200 = 40s at 30fps)</param>
        /// <param name="aheadFrames">Number of frames to keep ahead of the center (default 1200 = 40s at 30fps)</param>
        public FrameWindow(int behindFrames = 1200, int aheadFrames = 1200) {
            _behindFrames = behindFrames;
            _aheadFrames = aheadFrames;
        }

        /// <summary>
        /// Sets the total frame count (from metadata). Must be called before use.
        /// </summary>
        public void SetTotalFrameCount(int count) {
            _totalFrameCount = count;
        }

        public int WindowCenter => _windowCenter;

        public int WindowStart {
            get {
                int start = _windowCenter - _behindFrames;
                return start < 0 ? 0 : start;
            }
        }

        public int WindowEnd {
            get {
                int end = _windowCenter + _aheadFrames;
                return end > _totalFrameCount ? _totalFrameCount : end;
            }
        }

        /// <summary>
        /// Returns the frame at the given global index, or null if not loaded.
        /// Thread-safe via ConcurrentDictionary.
        /// </summary>
        public Frame this[int index] {
            get {
                _frames.TryGetValue(index, out var frame);
                return frame;
            }
        }

        /// <summary>
        /// Returns true if the frame at the given index is loaded in the window.
        /// </summary>
        public bool IsLoaded(int index) {
            return _frames.ContainsKey(index);
        }

        /// <summary>
        /// Returns true if the given chunk index has been loaded into the window.
        /// </summary>
        public bool IsChunkLoaded(int chunkIdx) {
            lock (_chunkLock) {
                return _loadedChunkIndices.Contains(chunkIdx);
            }
        }

        /// <summary>
        /// Loads a batch of frames into the window. Called from the background thread.
        /// Thread-safe via ConcurrentDictionary.
        /// </summary>
        /// <param name="startIndex">Global frame index of the first frame in the batch</param>
        /// <param name="frames">The deserialized frames</param>
        /// <param name="chunkIdx">The chunk index in the ChunkMap</param>
        public void LoadBatch(int startIndex, List<Frame> frames, int chunkIdx) {
            for (int i = 0; i < frames.Count; i++) {
                _frames[startIndex + i] = frames[i];
            }
            lock (_chunkLock) {
                _loadedChunkIndices.Add(chunkIdx);
            }
        }

        /// <summary>
        /// Updates the window center position. Called from the main thread.
        /// </summary>
        public void UpdateWindow(int newCenter) {
            _windowCenter = newCenter;
        }

        /// <summary>
        /// Evicts frames outside the current window [WindowStart, WindowEnd).
        /// Also unmarks evicted chunks. Called from the main thread only.
        /// </summary>
        /// <param name="chunkMap">ChunkMap to determine which chunks are fully outside the window</param>
        public void Evict(ChunkMap chunkMap) {
            if (chunkMap == null) return;

            int winStart = WindowStart;
            int winEnd = WindowEnd;

            // Find chunks that are entirely outside the window and evict them
            var chunksToRemove = new List<int>();
            lock (_chunkLock) {
                foreach (var chunkIdx in _loadedChunkIndices) {
                    if (chunkIdx >= chunkMap.Chunks.Length) continue;
                    var chunk = chunkMap.Chunks[chunkIdx];
                    int chunkEnd = chunk.startFrame + chunk.frameCount;
                    // Chunk is entirely before or after window
                    if (chunkEnd <= winStart || chunk.startFrame >= winEnd) {
                        chunksToRemove.Add(chunkIdx);
                    }
                }
                foreach (var idx in chunksToRemove) {
                    _loadedChunkIndices.Remove(idx);
                }
            }

            // Remove the frames belonging to evicted chunks
            foreach (var chunkIdx in chunksToRemove) {
                var chunk = chunkMap.Chunks[chunkIdx];
                for (int f = chunk.startFrame; f < chunk.startFrame + chunk.frameCount; f++) {
                    _frames.TryRemove(f, out _);
                }
            }
        }

        /// <summary>
        /// Clears all frames and chunk marks.
        /// </summary>
        public void Clear() {
            _frames.Clear();
            lock (_chunkLock) {
                _loadedChunkIndices.Clear();
            }
        }

        /// <summary>
        /// Returns an enumerator over loaded frames in index order.
        /// Used by FrameList's IEnumerable implementation in window mode.
        /// </summary>
        public IEnumerator<Frame> GetLoadedFramesEnumerator() {
            // Get sorted keys for deterministic iteration
            var keys = new List<int>(_frames.Keys);
            keys.Sort();
            foreach (var key in keys) {
                if (_frames.TryGetValue(key, out var frame))
                    yield return frame;
            }
        }

        public int LoadedCount => _frames.Count;
    }
}
