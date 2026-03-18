using VRRecorder.Binary;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    /// <summary>
    /// Immutable sorted array of chunks with timestamp-based lookup.
    /// </summary>
    public class PlaybackTimeline {
        private readonly int[] chunkFirstFrameIndices;
        private readonly int[] windowStartIndices;

        public PlaybackChunkInfo[] Chunks { get; }
        public int ChunkCount => Chunks.Length;

        
        public PlaybackTimeline(PlaybackChunkInfo[] chunks) {
            Chunks = chunks;
            var chunkStartTimestamps1 = new float[chunks.Length];
            chunkFirstFrameIndices = new int[chunks.Length];
            windowStartIndices = new int[chunks.Length];

            var currentFFI = 0;
            for(var i = 0; i < chunks.Length; i++) {
                chunkStartTimestamps1[i] = chunks[i].startTimestamp;
                if(chunks[i].firstFrameIndex != -1) {
                    currentFFI = chunks[i].firstFrameIndex;
                }
                chunkFirstFrameIndices[i] = currentFFI;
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

                while(effectiveStart > 0 && chunkStartTimestamps1[effectiveStart - 1] >= chunkStartTimestamps1[i]) {
                    effectiveStart--;
                }

                if(lastFrameBatchIdx != -1) {
                    effectiveStart = System.Math.Min(effectiveStart, lastFrameBatchIdx);
                }

                windowStartIndices[i] = effectiveStart;
            }
        }

        public int FindChunkForFrame(int globalFrameIndex) {
            if(chunkFirstFrameIndices.Length == 0) return 0;

            var chunkIndex = AlgorithmUtils.UpperBound(chunkFirstFrameIndices, globalFrameIndex);
            if(chunkIndex > 0) {
                chunkIndex--;
            }

            return chunkIndex;
        }

        public int GetEffectiveFrameStartIndex(int globalFrameIndex) {
            var baseIdx = FindChunkForFrame(globalFrameIndex);
            if(baseIdx < 0 || baseIdx >= windowStartIndices.Length) return 0;
            return windowStartIndices[baseIdx];
        }
    }
}