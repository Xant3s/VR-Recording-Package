using System;
using System.Collections.Generic;
using VRRecorder.Binary;

namespace VRRecorder.Core {
    /// <summary>
    /// Information about a chunk of data in the unified timeline.
    /// </summary>
    public struct PlaybackChunkInfo {
        public int TimelineIndex;           // Index in the sorted timeline array
        public int GlobalIndexEntryIdx;     // Index into the reader's raw index table
        
        public float StartTimestamp;
        public ChunkType Type;
        public bool IsCommentary;
        public string AnnotationName;
        
        // For FrameBatch
        public int FirstFrameIndex;
        public int FrameCount;
        
        // For Audio
        public string AudioFileName;
        public bool IsHeaderChunk;
    }

    public class PlaybackTimeline {
        private PlaybackChunkInfo[] _timeline;
        private float[] _chunkStartTimestamps;
        
        // Sliding window state
        private int _headIndex;
        private int _tailIndex;
        
        private readonly int _lookAheadChunks = 10;
        private readonly int _keepBehindChunks = 2;

        public PlaybackChunkInfo[] Chunks => _timeline;
        public int Count => _timeline?.Length ?? 0;

        public PlaybackTimeline(int lookAhead = 10, int keepBehind = 2) {
            _lookAheadChunks = lookAhead;
            _keepBehindChunks = keepBehind;
            Clear();
        }

        public void SetTimeline(PlaybackChunkInfo[] chunks) {
            _timeline = chunks;
            _chunkStartTimestamps = new float[chunks.Length];
            for (var i = 0; i < chunks.Length; i++) {
                _chunkStartTimestamps[i] = chunks[i].StartTimestamp;
                chunks[i].TimelineIndex = i; // Ensure index matches
            }
            ClearWindow();
        }

        public void Clear() {
            _timeline = Array.Empty<PlaybackChunkInfo>();
            _chunkStartTimestamps = Array.Empty<float>();
            ClearWindow();
        }

        private void ClearWindow() {
            _headIndex = -1;
            _tailIndex = -1;
        }

        /// <summary>
        /// Updates the sliding window based on the current playback time.
        /// Returns lists of chunks that should be loaded and evicted to maintain the window.
        /// </summary>
        public void Update(float timeInSeconds, List<PlaybackChunkInfo> toLoad, List<PlaybackChunkInfo> toEvict) {
            toLoad.Clear();
            toEvict.Clear();

            if (_timeline.Length == 0) return;

            var currentChunkIdx = FindChunkForTime(timeInSeconds);
            
            var newTail = Math.Max(0, currentChunkIdx - _keepBehindChunks);
            var newHead = Math.Min(_timeline.Length - 1, currentChunkIdx + _lookAheadChunks);

            // If window was uninitialized (first frame or after seek)
            if (_headIndex == -1) {
                for (var i = newTail; i <= newHead; i++) {
                    toLoad.Add(_timeline[i]);
                }
            } else {
                // Determine evicted: old chunks that are outside the new bounds
                for(var i = _tailIndex; i <= _headIndex; i++) {
                    if (i < newTail || i > newHead) {
                        toEvict.Add(_timeline[i]);
                    }
                }
                
                // Determine loaded: new chunks that were outside the old bounds
                for (var i = newTail; i <= newHead; i++) {
                    if (i < _tailIndex || i > _headIndex) {
                        toLoad.Add(_timeline[i]);
                    }
                }
            }

            _tailIndex = newTail;
            _headIndex = newHead;
        }

        /// <summary>
        /// Force an eviction of the entire window (e.g., when jumping/seeking far away or changing timeline).
        /// </summary>
        public void EvictAll(List<PlaybackChunkInfo> toEvict) {
            toEvict.Clear();
            if (_headIndex != -1) {
                for (var i = _tailIndex; i <= _headIndex; i++) {
                    toEvict.Add(_timeline[i]);
                }
            }
            ClearWindow();
        }

        public int FindChunkForTime(float time) {
            if (_chunkStartTimestamps.Length == 0) return 0;
            
            // Binary search
            int lo = 0, hi = _chunkStartTimestamps.Length - 1;
            while (lo < hi) {
                var mid = lo + (hi - lo) / 2;
                if (_chunkStartTimestamps[mid] < time)
                    lo = mid + 1;
                else
                    hi = mid;
            }
            
            if (lo > 0 && _chunkStartTimestamps[lo] > time) {
                lo--;
            }
            return lo;
        }
    }
}
