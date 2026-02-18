using System.Collections.Concurrent;
using System.Collections.Generic;
using VRRecorder.Core;

namespace VRRecorder.Binary {
    /// <summary>
    /// Forward-only sparse frame storage with sliding window eviction.
    /// Window covers [center, center + aheadFrames). Past frames are evicted immediately.
    /// Thread-safe: ConcurrentDictionary for frame storage, lock for chunk tracking.
    /// Background thread calls LoadBatch; main thread calls Evict and the indexer.
    /// </summary>
    public class FrameWindow {
        private readonly ConcurrentDictionary<int, VRRecorder.Core.Frame> _frames = new();
        private readonly HashSet<int> _loadedChunkIndices = new();
        private readonly object _chunkLock = new();

        private volatile int _windowCenter;
        private readonly int _aheadFrames;
        private int _totalFrameCount;

        // Object Pool for Frames
        private readonly ConcurrentBag<VRRecorder.Core.Frame> _framePool = new();

        /// <summary>
        /// Creates a forward-only FrameWindow.
        /// </summary>
        /// <param name="aheadFrames">Number of frames to keep ahead of the center (default 1800 = 60s at 30fps)</param>
        public FrameWindow(int aheadFrames = 1800) {
            _aheadFrames = aheadFrames;
        }

        /// <summary>
        /// Sets the total frame count (from metadata). Must be called before use.
        /// </summary>
        public void SetTotalFrameCount(int count) {
            _totalFrameCount = count;
        }

        public int WindowCenter => _windowCenter;

        /// <summary>
        /// Window starts at center — past frames are discarded immediately.
        /// </summary>
        public int WindowStart => _windowCenter;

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
        public VRRecorder.Core.Frame this[int index] {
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
        /// Gets a frame from the pool or creates a new one.
        /// </summary>
        public VRRecorder.Core.Frame AcquireFrame() {
            if (_framePool.TryTake(out var frame)) {
                return frame;
            }
            return new VRRecorder.Core.Frame();
        }

        /// <summary>
        /// Loads a batch of frames into the window. Called from the background thread.
        /// Thread-safe via ConcurrentDictionary.
        /// </summary>
        /// <param name="startIndex">Global frame index of the first frame in the batch</param>
        /// <param name="frames">The deserialized frames</param>
        /// <param name="chunkIdx">The chunk index in the ChunkMap</param>
        public void LoadBatch(int startIndex, List<VRRecorder.Core.Frame> frames, int chunkIdx) {
            for (int i = 0; i < frames.Count; i++) {
                _frames.TryAdd(startIndex + i, frames[i]);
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
        /// Past frames (before center) are discarded immediately.
        /// Also unmarks evicted chunks. Called from the main thread only.
        /// Frames are returned to the pool.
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
                    if (_frames.TryRemove(f, out var frame)) {
                        _framePool.Add(frame);
                    }
                }
            }
        }

        /// <summary>
        /// Clears all frames and chunk marks.
        /// </summary>
        public void Clear() {
            foreach (var frame in _frames.Values) {
                _framePool.Add(frame);
            }
            _frames.Clear();
            lock (_chunkLock) {
                _loadedChunkIndices.Clear();
            }
        }

        /// <summary>
        /// Returns an enumerator over loaded frames in index order.
        /// Used by FrameList's IEnumerable implementation in window mode.
        /// </summary>
        public IEnumerator<VRRecorder.Core.Frame> GetLoadedFramesEnumerator() {
            // Get sorted keys for deterministic iteration
            var keys = new List<int>(_frames.Keys);
            keys.Sort();
            foreach (var key in keys) {
                if (_frames.TryGetValue(key, out var frame))
                    yield return frame;
            }
        }

        public int LoadedCount => _frames.Count;
        public int PoolCount => _framePool.Count;
    }
}
