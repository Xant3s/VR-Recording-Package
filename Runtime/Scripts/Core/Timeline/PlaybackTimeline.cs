using VRRecorder.Utils;

namespace VRRecorder.Core {
    /// <summary>
    /// Immutable sorted array of chunks with timestamp-based lookup.
    /// </summary>
    public class PlaybackTimeline {
        private readonly float[] chunkStartTimestamps;

        public PlaybackChunkInfo[] Chunks { get; }
        public int ChunkCount => Chunks.Length;

        
        public PlaybackTimeline(PlaybackChunkInfo[] chunks) {
            Chunks = chunks;
            chunkStartTimestamps = new float[chunks.Length];
            for(var i = 0; i < chunks.Length; i++) {
                chunkStartTimestamps[i] = chunks[i].startTimestamp;
                chunks[i].timelineIndex = i;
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
    }
}