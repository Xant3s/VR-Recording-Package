using System;
using System.Collections.Generic;
using VRRecorder.Binary;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    public class PlaybackTimeline {
        private float[] chunkStartTimestamps;

        // Sliding window state
        private readonly StreamingSettings settings;
        private int activeChunkIndex;
        private int lookAheadEndIndex;

        public PlaybackChunkInfo[] Chunks { get; private set; }

        public int ChunkCount => Chunks?.Length ?? 0;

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
            lookAheadEndIndex = -1;
            activeChunkIndex = -1;
        }

        /// <summary>
        /// Updates the sliding window based on the current playback time.
        /// Returns lists of chunks that should be loaded and evicted to maintain the window.
        /// </summary>
        public void Update(float timeInSeconds, List<PlaybackChunkInfo> toLoad, List<PlaybackChunkInfo> toEvict) {
            toLoad.Clear();
            toEvict.Clear();

            if(ChunkCount == 0) return;

            var newActiveIndex = FindChunkForTime(timeInSeconds);
            var newLookAheadEnd = Math.Min(ChunkCount - 1, newActiveIndex + settings.lookAheadChunks);

            if(IsWindowUninitialized) {
                InitializeWindow(newActiveIndex, newLookAheadEnd, toLoad);
            }
            else {
                UpdateSlidingWindow(newActiveIndex, newLookAheadEnd, toLoad, toEvict);
            }

            activeChunkIndex = newActiveIndex;
            lookAheadEndIndex = newLookAheadEnd;
        }

        private void InitializeWindow(int newActiveIndex, int newLookAheadEnd, List<PlaybackChunkInfo> toLoad) {
            for(var i = newActiveIndex; i <= newLookAheadEnd; i++) {
                toLoad.Add(Chunks[i]);
            }
        }

        private void UpdateSlidingWindow(int newActiveIndex, int newLookAheadEnd, List<PlaybackChunkInfo> toLoad, List<PlaybackChunkInfo> toEvict) {
            for(var i = activeChunkIndex; i <= lookAheadEndIndex; i++) {
                if(IsOutsideRange(i, newActiveIndex, newLookAheadEnd)) {
                    toEvict.Add(Chunks[i]);
                }
            }

            for(var i = newActiveIndex; i <= newLookAheadEnd; i++) {
                if(IsOutsideRange(i, activeChunkIndex, lookAheadEndIndex)) {
                    toLoad.Add(Chunks[i]);
                }
            }
        }

        /// <summary>
        /// Force an eviction of the entire window (e.g., when jumping/seeking far away or changing timeline).
        /// </summary>
        public void EvictAll(List<PlaybackChunkInfo> toEvict) {
            toEvict.Clear();
            if(lookAheadEndIndex != -1) {
                for(var i = activeChunkIndex; i <= lookAheadEndIndex; i++) {
                    toEvict.Add(Chunks[i]);
                }
            }

            ClearWindow();
        }

        public int FindChunkForTime(float time) {
            if(chunkStartTimestamps == null || chunkStartTimestamps.Length == 0) return 0;

            var chunkIndex = AlgorithmUtils.UpperBound(chunkStartTimestamps, time);
            if(chunkIndex > 0) {
                chunkIndex--;
            }

            return chunkIndex;
        }
        
        private static bool IsOutsideRange(int index, int rangeStart, int rangeEnd) {
            return index < rangeStart || index > rangeEnd;
        }
        
        private bool IsWindowUninitialized => lookAheadEndIndex == -1;
    }
}