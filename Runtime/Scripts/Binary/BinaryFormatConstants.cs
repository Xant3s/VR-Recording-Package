namespace VRRecorder.Binary {
    public static class BinaryFormatConstants {
        public const string fileIdentifier = "VRRC";
        public const int version = 1;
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
