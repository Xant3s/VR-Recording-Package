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
                if(chunks[i].firstFrameIndex != -1 && !chunks[i].isVoiceover) {
                    currentFirstFrameIndex = chunks[i].firstFrameIndex;
                }
                chunkFirstFrameIndices[i] = currentFirstFrameIndex;
                chunks[i].timelineIndex = i;
            }

            var lastFrameBatchIdx = -1;
            for(var i = 0; i < chunks.Length; i++) {
                if(chunks[i].type == ChunkType.FrameBatch && !chunks[i].isVoiceover) {
                    lastFrameBatchIdx = i;
                }

                var effectiveStart = i;

                for(var j = i - 1; j >= 0; j--) {
                    if(chunks[j].isVoiceover) continue;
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