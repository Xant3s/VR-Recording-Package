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

        public ChunkEntry(ulong id, ulong offset, uint size, ChunkType type) {
            this.id = id;
            this.offset = offset;
            this.size = size;
            this.type = type;
        }
    }
}
