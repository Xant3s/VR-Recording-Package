using System.Collections.Generic;

namespace VRRecorder.Binary {
    /// <summary>
    /// Tracks which chunks in the timeline are currently loaded.
    /// Manages the desired load range based on playback position.
    /// </summary>
    public class SlidingWindow {
        private readonly HashSet<int> _loadedChunks = new();
        private int _windowAhead;
        private int _windowBehind;
        private int _totalChunkCount;

        public SlidingWindow(int windowAhead = 30, int windowBehind = 2) {
            _windowAhead = windowAhead;
            _windowBehind = windowBehind;
        }

        public void SetTotalChunkCount(int count) {
            _totalChunkCount = count;
        }

        /// <summary>
        /// Returns the range [start, end) of chunk indices that should be loaded
        /// for the given playback chunk index.
        /// </summary>
        public (int start, int end) GetDesiredRange(int playbackChunkIdx) {
            int start = System.Math.Max(0, playbackChunkIdx - _windowBehind);
            int end = System.Math.Min(_totalChunkCount, playbackChunkIdx + _windowAhead);
            return (start, end);
        }

        /// <summary>
        /// Returns chunk indices that need to be loaded for the given playback position.
        /// Prioritizes the playback chunk first, then loads outward.
        /// </summary>
        public List<int> GetChunksToLoad(int playbackChunkIdx) {
            var (start, end) = GetDesiredRange(playbackChunkIdx);
            var toLoad = new List<int>();

            // Load the playback chunk first
            if (!_loadedChunks.Contains(playbackChunkIdx) && playbackChunkIdx < _totalChunkCount) {
                toLoad.Add(playbackChunkIdx);
            }

            // Then load outward from playback position
            for (int i = playbackChunkIdx + 1; i < end; i++) {
                if (!_loadedChunks.Contains(i)) {
                    toLoad.Add(i);
                }
            }

            // Also load a few behind for small backward seeks
            for (int i = playbackChunkIdx - 1; i >= start; i--) {
                if (!_loadedChunks.Contains(i)) {
                    toLoad.Add(i);
                }
            }

            return toLoad;
        }

        /// <summary>
        /// Returns chunk indices that should be evicted (outside the desired range).
        /// </summary>
        public List<int> GetChunksToEvict(int playbackChunkIdx) {
            var (start, end) = GetDesiredRange(playbackChunkIdx);
            var toEvict = new List<int>();
            foreach (var idx in _loadedChunks) {
                if (idx < start || idx >= end) {
                    toEvict.Add(idx);
                }
            }
            return toEvict;
        }

        public void MarkLoaded(int chunkIdx) {
            _loadedChunks.Add(chunkIdx);
        }

        public void MarkEvicted(int chunkIdx) {
            _loadedChunks.Remove(chunkIdx);
        }

        public bool IsLoaded(int chunkIdx) {
            return _loadedChunks.Contains(chunkIdx);
        }

        /// <summary>
        /// Clear all loaded state (e.g. when switching between primary/insertion).
        /// </summary>
        public void Clear() {
            _loadedChunks.Clear();
        }
    }
}
