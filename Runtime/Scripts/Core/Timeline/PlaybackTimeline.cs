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
            chunkFirstFrameIndices = new int[chunks.Length];
            windowStartIndices = new int[chunks.Length];

            var currentFirstFrameIndex = 0;
            for(var i = 0; i < chunks.Length; i++) {
                if(chunks[i].firstFrameIndex != -1) {
                    currentFirstFrameIndex = chunks[i].firstFrameIndex;
                }
                chunkFirstFrameIndices[i] = currentFirstFrameIndex;
                chunks[i].timelineIndex = i;
            }

            // Pre-calculate the "effective start" for each chunk.
            // This is the index of the earliest chunk that HAS data for this chunk's start time.
            var lastFrameBatchIdx = -1;
            for(var i = 0; i < chunks.Length; i++) {
                if(chunks[i].type == ChunkType.FrameBatch) {
                    lastFrameBatchIdx = i;
                }

                var effectiveStart = i;

                // Look back to find the earliest chunk that overlaps this chunk's start time.
                // An audio chunk starting at 5s with 10s duration covers up to 15s.
                // If this chunk starts at 12s, we must include the 5s audio chunk.
                for(var j = i - 1; j >= 0; j--) {
                    var chunkEnd = chunks[j].startTimestamp + chunks[j].durationSeconds;
                    if(chunkEnd > chunks[i].startTimestamp + 0.001f) {
                        effectiveStart = j;
                    }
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