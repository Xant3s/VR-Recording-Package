namespace VRRecorder.Binary {
    public static class BinaryFormatConstants {
        public const string fileIdentifier = "VRRC";
        public const int version = 1;

        /// <summary>
        /// Header contains: file identifier (4) + version (4) + indexPointer (8)
        /// </summary>
        public const int headerSize = 16;
        
        /// <summary>
        /// Offset within the header to the 8-byte index pointer.
        /// </summary>
        public const int indexPointerOffsetSize = 8;
    }

    public readonly struct ChunkEntry {
        public readonly ulong id;
        public readonly ulong offset;
        public readonly uint size;
        public readonly ChunkType type;
        public readonly float timestamp;
        public readonly int frameCount;
        public readonly string streamId;
        public readonly bool hasEvents;
        public readonly float durationSeconds;

        public ChunkEntry(ulong id, ulong offset, uint size, ChunkType type,
            float timestamp = 0, int frameCount = 0, string streamId = null,
            bool hasEvents = false, float durationSeconds = 0) {
            this.id = id;
            this.offset = offset;
            this.size = size;
            this.type = type;
            this.timestamp = timestamp;
            this.frameCount = frameCount;
            this.streamId = streamId;
            this.hasEvents = hasEvents;
            this.durationSeconds = durationSeconds;
        }
    }
}
