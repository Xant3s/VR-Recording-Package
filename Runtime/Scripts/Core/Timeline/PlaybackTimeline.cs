using System;
using System.Collections.Generic;
using VRRecorder.Binary;

namespace VRRecorder.Core {
    /// <summary>
    /// Information about a chunk of data in the unified timeline.
    /// </summary>
    public struct PlaybackChunkInfo {
        public int timelineIndex; // Index in the sorted timeline array
        public int globalIndexEntryIdx; // Index into the reader's raw index table

        public float startTimestamp;
        public ChunkType type;
        public bool isCommentary;
        public string annotationName;

        // For FrameBatch
        public int firstFrameIndex;

        // For Audio
        public string audioStreamId;
        public bool isHeaderChunk;
    }

    public class PlaybackTimeline {
        private float[] chunkStartTimestamps;

        // Sliding window state
        private readonly StreamingSettings settings;
        private int headIndex;
        private int tailIndex;

        public PlaybackChunkInfo[] Chunks { get; private set; }

        public int Count => Chunks?.Length ?? 0;

        public PlaybackTimeline() {
            settings = StreamingSettings.Instance;
            Clear();
        }

        public void SetTimeline(PlaybackChunkInfo[] chunks) {
            Chunks = chunks;
            chunkStartTimestamps = new float[chunks.Length];
            for(var i = 0; i < chunks.Length; i++) {
                chunkStartTimestamps[i] = chunks[i].startTimestamp;
                chunks[i].timelineIndex = i;
            }

            ClearWindow();
        }

        private void Clear() {
            Chunks = Array.Empty<PlaybackChunkInfo>();
            chunkStartTimestamps = Array.Empty<float>();
            ClearWindow();
        }

        private void ClearWindow() {
            headIndex = -1;
            tailIndex = -1;
        }

        /// <summary>
        /// Updates the sliding window based on the current playback time.
        /// Returns lists of chunks that should be loaded and evicted to maintain the window.
        /// </summary>
        public void Update(float timeInSeconds, List<PlaybackChunkInfo> toLoad, List<PlaybackChunkInfo> toEvict) {
            toLoad.Clear();
            toEvict.Clear();

            if(Chunks.Length == 0) return;

            var currentChunkIdx = FindChunkForTime(timeInSeconds);

            var newHead = Math.Min(Chunks.Length - 1, currentChunkIdx + settings.lookAheadChunks);

            // If window was uninitialized (first frame or after seek)
            if(headIndex == -1) {
                for(var i = currentChunkIdx; i <= newHead; i++) {
                    toLoad.Add(Chunks[i]);
                }
            }
            else {
                // Determine evicted: old chunks that are outside the new bounds
                for(var i = tailIndex; i <= headIndex; i++) {
                    if(i < currentChunkIdx || i > newHead) {
                        toEvict.Add(Chunks[i]);
                    }
                }

                // Determine loaded: new chunks that were outside the old bounds
                for(var i = currentChunkIdx; i <= newHead; i++) {
                    if(i < tailIndex || i > headIndex) {
                        toLoad.Add(Chunks[i]);
                    }
                }
            }

            tailIndex = currentChunkIdx;
            headIndex = newHead;
        }

        /// <summary>
        /// Force an eviction of the entire window (e.g., when jumping/seeking far away or changing timeline).
        /// </summary>
        public void EvictAll(List<PlaybackChunkInfo> toEvict) {
            toEvict.Clear();
            if(headIndex != -1) {
                for(var i = tailIndex; i <= headIndex; i++) {
                    toEvict.Add(Chunks[i]);
                }
            }

            ClearWindow();
        }

        public int FindChunkForTime(float time) {
            if(chunkStartTimestamps.Length == 0) return 0;

            // Binary search
            int lo = 0,
                hi = chunkStartTimestamps.Length - 1;
            while(lo < hi) {
                var mid = lo + (hi - lo) / 2;
                if(chunkStartTimestamps[mid] < time)
                    lo = mid + 1;
                else
                    hi = mid;
            }

            if(lo > 0 && chunkStartTimestamps[lo] > time) {
                lo--;
            }

            return lo;
        }
    }
}