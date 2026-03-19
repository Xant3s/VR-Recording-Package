using System;
using System.Collections.Generic;
using VRRecorder.Binary;

namespace VRRecorder.Core {
    /// <summary>
    /// Sliding window over a PlaybackTimeline. Tracks which chunks are currently
    /// in the window and produces load/evict lists as playback advances.
    /// </summary>
    public class SlidingWindow {
        private readonly StreamingSettings settings = StreamingSettingsProvider.Settings;
        private int activeChunkIndex = -1;
        private int lookAheadEndIndex = -1;

        public PlaybackTimeline Timeline { get; private set; }


        public void SetTimeline(PlaybackTimeline newTimeline) {
            Timeline = newTimeline;
            ResetIndices();
        }

        /// <summary>
        /// Updates the sliding window based on the current playback frame index.
        /// Populates lists of chunks that should be loaded and evicted.
        /// </summary>
        public void Update(int frameIndex, List<PlaybackChunkInfo> toLoad, List<PlaybackChunkInfo> toEvict) {
            toLoad.Clear();
            toEvict.Clear();

            if(Timeline == null || Timeline.ChunkCount == 0) return;

            var newActiveIndex = Timeline.GetEffectiveFrameStartIndex(frameIndex);
            var baseIndex = Timeline.FindChunkForFrame(frameIndex);
            var newLookAheadEnd = Math.Min(Timeline.ChunkCount - 1, baseIndex + settings.lookAheadChunks);

            if(IsWindowUninitialized) {
                CollectRange(newActiveIndex, newLookAheadEnd, toLoad);
            }
            else {
                CollectChunksOutsideRange(activeChunkIndex, lookAheadEndIndex, newActiveIndex, newLookAheadEnd, toEvict);
                CollectChunksOutsideRange(newActiveIndex, newLookAheadEnd, activeChunkIndex, lookAheadEndIndex, toLoad);
            }

            activeChunkIndex = newActiveIndex;
            lookAheadEndIndex = newLookAheadEnd;
        }

        /// <summary>
        /// Force an eviction of the entire window.
        /// </summary>
        public void EvictAll(List<PlaybackChunkInfo> toEvict) {
            toEvict.Clear();
            if(!IsWindowUninitialized) {
                CollectRange(activeChunkIndex, lookAheadEndIndex, toEvict);
            }

            ResetIndices();
        }

        private void ResetIndices() {
            activeChunkIndex = -1;
            lookAheadEndIndex = -1;
        }

        private bool IsWindowUninitialized => lookAheadEndIndex == -1;

        private void CollectRange(int from, int to, List<PlaybackChunkInfo> result) {
            for(var i = from; i <= to; i++) {
                result.Add(Timeline.Chunks[i]);
            }
        }

        private void CollectChunksOutsideRange(int scanFrom, int scanTo, int excludeFrom, int excludeTo, List<PlaybackChunkInfo> result) {
            for(var i = scanFrom; i <= scanTo; i++) {
                if(i < excludeFrom || i > excludeTo) {
                    result.Add(Timeline.Chunks[i]);
                }
            }
        }
    }
}
