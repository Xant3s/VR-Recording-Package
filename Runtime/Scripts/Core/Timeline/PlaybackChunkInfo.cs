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
        public float durationSeconds;
    }
}
