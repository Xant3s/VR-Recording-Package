using VRRecorder.Binary;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    /// <summary>
    /// Immutable sorted array of chunks with timestamp-based lookup.
    /// </summary>
    public class PlaybackTimeline {
        private readonly float[] chunkStartTimestamps;
        private readonly int[] windowStartIndices;

        public PlaybackChunkInfo[] Chunks { get; }
        public int ChunkCount => Chunks.Length;

        
        public PlaybackTimeline(PlaybackChunkInfo[] chunks) {
            Chunks = chunks;
            chunkStartTimestamps = new float[chunks.Length];
            windowStartIndices = new int[chunks.Length];

            for(var i = 0; i < chunks.Length; i++) {
                chunkStartTimestamps[i] = chunks[i].startTimestamp;
                chunks[i].timelineIndex = i;
            }

            // Pre-calculate the "effective start" for each chunk.
            // This is the index of the earliest chunk that MUST be loaded to play this chunk correctly.
            var lastFrameBatchIdx = -1;
            for(var i = 0; i < chunks.Length; i++) {
                if(chunks[i].type == ChunkType.FrameBatch) {
                    lastFrameBatchIdx = i;
                }

                var effectiveStart = i;

                while(effectiveStart > 0 && chunkStartTimestamps[effectiveStart - 1] >= chunkStartTimestamps[i]) {
                    effectiveStart--;
                }

                if(lastFrameBatchIdx != -1) {
                    effectiveStart = System.Math.Min(effectiveStart, lastFrameBatchIdx);
                }

                windowStartIndices[i] = effectiveStart;
            }
        }

        public int FindChunkForTime(float time) {
            if(chunkStartTimestamps.Length == 0) return 0;

            var chunkIndex = AlgorithmUtils.UpperBound(chunkStartTimestamps, time);
            if(chunkIndex > 0) {
                chunkIndex--;
            }

            return chunkIndex;
        }

        public int GetEffectiveStartIndex(float time) {
            var baseIdx = FindChunkForTime(time);
            if(baseIdx < 0 || baseIdx >= windowStartIndices.Length) return 0;
            return windowStartIndices[baseIdx];
        }
    }
}