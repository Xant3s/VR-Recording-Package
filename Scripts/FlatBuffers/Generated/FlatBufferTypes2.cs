// Hand-written FlatBuffers table classes for VR Recording (Part 2)
// Based on flatc-generated code patterns

using Google.FlatBuffers;

namespace VRRecorder.Binary {

    // Table: Bookmark
    public struct Bookmark : IFlatbufferObject {
        private Table __p;
        public ByteBuffer ByteBuffer => __p.bb;

        public void __init(int i, ByteBuffer bb) { __p = new Table(i, bb); }
        public Bookmark __assign(int i, ByteBuffer bb) { __init(i, bb); return this; }

        public float Timestamp { get { int o = __p.__offset(4); return o != 0 ? __p.bb.GetFloat(o + __p.bb_pos) : 0f; } }

        public static Offset<Bookmark> CreateBookmark(FlatBufferBuilder builder, float timestamp) {
            builder.StartTable(1);
            AddTimestamp(builder, timestamp);
            return EndBookmark(builder);
        }

        public static void StartBookmark(FlatBufferBuilder builder) { builder.StartTable(1); }
        public static void AddTimestamp(FlatBufferBuilder builder, float timestamp) { builder.AddFloat(0, timestamp, 0f); }
        public static Offset<Bookmark> EndBookmark(FlatBufferBuilder builder) {
            int o = builder.EndTable();
            return new Offset<Bookmark>(o);
        }
    }

    // Table: Annotation
    public struct Annotation : IFlatbufferObject {
        private Table __p;
        public ByteBuffer ByteBuffer => __p.bb;

        public void __init(int i, ByteBuffer bb) { __p = new Table(i, bb); }
        public Annotation __assign(int i, ByteBuffer bb) { __init(i, bb); return this; }

        public float Timestamp { get { int o = __p.__offset(4); return o != 0 ? __p.bb.GetFloat(o + __p.bb_pos) : 0f; } }
        public float DurationSeconds { get { int o = __p.__offset(6); return o != 0 ? __p.bb.GetFloat(o + __p.bb_pos) : 0f; } }


        public static Offset<Annotation> CreateAnnotation(FlatBufferBuilder builder, float timestamp, float durationSeconds, StringOffset fileNameOffset) {
            builder.StartTable(3);
            AddFileName(builder, fileNameOffset);
            AddDurationSeconds(builder, durationSeconds);
            AddTimestamp(builder, timestamp);
            return EndAnnotation(builder);
        }

        public static void StartAnnotation(FlatBufferBuilder builder) { builder.StartTable(3); }
        public static void AddTimestamp(FlatBufferBuilder builder, float timestamp) { builder.AddFloat(0, timestamp, 0f); }
        public static void AddDurationSeconds(FlatBufferBuilder builder, float duration) { builder.AddFloat(1, duration, 0f); }
        public static void AddFileName(FlatBufferBuilder builder, StringOffset offset) { builder.AddOffset(2, offset.Value, 0); }
        public static Offset<Annotation> EndAnnotation(FlatBufferBuilder builder) {
            int o = builder.EndTable();
            return new Offset<Annotation>(o);
        }
    }

    // Table: AudioChunk
    public struct AudioChunk : IFlatbufferObject {
        private Table __p;
        public ByteBuffer ByteBuffer => __p.bb;

        public void __init(int i, ByteBuffer bb) { __p = new Table(i, bb); }
        public AudioChunk __assign(int i, ByteBuffer bb) { __init(i, bb); return this; }

        public int DataLength { get { int o = __p.__offset(4); return o != 0 ? __p.__vector_len(o) : 0; } }
        public byte Data(int j) { int o = __p.__offset(4); return o != 0 ? __p.bb.Get(__p.__vector(o) + j) : (byte)0; }
        public float Timestamp { get { int o = __p.__offset(6); return o != 0 ? __p.bb.GetFloat(o + __p.bb_pos) : 0f; } }
        public float DurationSeconds { get { int o = __p.__offset(8); return o != 0 ? __p.bb.GetFloat(o + __p.bb_pos) : 0f; } }
        public string FileName { get { int o = __p.__offset(10); return o != 0 ? __p.__string(o + __p.bb_pos) : null; } }

        public static Offset<AudioChunk> CreateAudioChunk(FlatBufferBuilder builder, VectorOffset dataOffset, float timestamp, float durationSeconds, StringOffset fileNameOffset) {
            builder.StartTable(4);
            AddFileName(builder, fileNameOffset);
            AddDurationSeconds(builder, durationSeconds);
            AddTimestamp(builder, timestamp);
            AddData(builder, dataOffset);
            return EndAudioChunk(builder);
        }

        public static void StartAudioChunk(FlatBufferBuilder builder) { builder.StartTable(4); }
        public static void AddData(FlatBufferBuilder builder, VectorOffset offset) { builder.AddOffset(0, offset.Value, 0); }
        public static void AddTimestamp(FlatBufferBuilder builder, float timestamp) { builder.AddFloat(1, timestamp, 0f); }
        public static void AddDurationSeconds(FlatBufferBuilder builder, float duration) { builder.AddFloat(2, duration, 0f); }
        public static void AddFileName(FlatBufferBuilder builder, StringOffset offset) { builder.AddOffset(3, offset.Value, 0); }
        public static VectorOffset CreateDataVector(FlatBufferBuilder builder, byte[] data) { builder.StartVector(1, data.Length, 1); for (int i = data.Length - 1; i >= 0; i--) builder.AddByte(data[i]); return builder.EndVector(); }
        public static Offset<AudioChunk> EndAudioChunk(FlatBufferBuilder builder) {
            int o = builder.EndTable();
            return new Offset<AudioChunk>(o);
        }
    }

    // Table: Metadata
    public struct Metadata : IFlatbufferObject {
        private Table __p;
        public ByteBuffer ByteBuffer => __p.bb;

        public void __init(int i, ByteBuffer bb) { __p = new Table(i, bb); }
        public Metadata __assign(int i, ByteBuffer bb) { __init(i, bb); return this; }

        public string SavegameId { get { int o = __p.__offset(4); return o != 0 ? __p.__string(o + __p.bb_pos) : null; } }
        public int FramesPerSecond { get { int o = __p.__offset(6); return o != 0 ? __p.bb.GetInt(o + __p.bb_pos) : 0; } }
        public int TotalFrameCount { get { int o = __p.__offset(8); return o != 0 ? __p.bb.GetInt(o + __p.bb_pos) : 0; } }
        public float ClipLengthSeconds { get { int o = __p.__offset(10); return o != 0 ? __p.bb.GetFloat(o + __p.bb_pos) : 0f; } }
        public float FirstFrameTimestamp { get { int o = __p.__offset(12); return o != 0 ? __p.bb.GetFloat(o + __p.bb_pos) : 0f; } }
        public float LastFrameTimestamp { get { int o = __p.__offset(14); return o != 0 ? __p.bb.GetFloat(o + __p.bb_pos) : 0f; } }
        public int BookmarksLength { get { int o = __p.__offset(16); return o != 0 ? __p.__vector_len(o) : 0; } }
        public Bookmark? Bookmarks(int j) { int o = __p.__offset(16); return o != 0 ? (Bookmark?)new Bookmark().__assign(__p.__indirect(__p.__vector(o) + j * 4), __p.bb) : null; }
        public int CommentariesLength { get { int o = __p.__offset(18); return o != 0 ? __p.__vector_len(o) : 0; } }
        public Annotation? Commentaries(int j) { int o = __p.__offset(18); return o != 0 ? (Annotation?)new Annotation().__assign(__p.__indirect(__p.__vector(o) + j * 4), __p.bb) : null; }
        public int InsertionsLength { get { int o = __p.__offset(20); return o != 0 ? __p.__vector_len(o) : 0; } }
        public Annotation? Insertions(int j) { int o = __p.__offset(20); return o != 0 ? (Annotation?)new Annotation().__assign(__p.__indirect(__p.__vector(o) + j * 4), __p.bb) : null; }

        public static Offset<Metadata> CreateMetadata(FlatBufferBuilder builder,
            StringOffset savegameIdOffset = default,
            int framesPerSecond = 0,
            int totalFrameCount = 0,
            float clipLengthSeconds = 0f,
            float firstFrameTimestamp = 0f,
            float lastFrameTimestamp = 0f,
            VectorOffset bookmarksOffset = default,
            VectorOffset commentariesOffset = default,
            VectorOffset insertionsOffset = default) {
            builder.StartTable(9);
            AddInsertions(builder, insertionsOffset);
            AddCommentaries(builder, commentariesOffset);
            AddBookmarks(builder, bookmarksOffset);
            AddLastFrameTimestamp(builder, lastFrameTimestamp);
            AddFirstFrameTimestamp(builder, firstFrameTimestamp);
            AddClipLengthSeconds(builder, clipLengthSeconds);
            AddTotalFrameCount(builder, totalFrameCount);
            AddFramesPerSecond(builder, framesPerSecond);
            AddSavegameId(builder, savegameIdOffset);
            return EndMetadata(builder);
        }

        public static void StartMetadata(FlatBufferBuilder builder) { builder.StartTable(9); }
        public static void AddSavegameId(FlatBufferBuilder builder, StringOffset offset) { builder.AddOffset(0, offset.Value, 0); }
        public static void AddFramesPerSecond(FlatBufferBuilder builder, int fps) { builder.AddInt(1, fps, 0); }
        public static void AddTotalFrameCount(FlatBufferBuilder builder, int count) { builder.AddInt(2, count, 0); }
        public static void AddClipLengthSeconds(FlatBufferBuilder builder, float length) { builder.AddFloat(3, length, 0f); }
        public static void AddFirstFrameTimestamp(FlatBufferBuilder builder, float ts) { builder.AddFloat(4, ts, 0f); }
        public static void AddLastFrameTimestamp(FlatBufferBuilder builder, float ts) { builder.AddFloat(5, ts, 0f); }
        public static void AddBookmarks(FlatBufferBuilder builder, VectorOffset offset) { builder.AddOffset(6, offset.Value, 0); }
        public static void AddCommentaries(FlatBufferBuilder builder, VectorOffset offset) { builder.AddOffset(7, offset.Value, 0); }
        public static void AddInsertions(FlatBufferBuilder builder, VectorOffset offset) { builder.AddOffset(8, offset.Value, 0); }
        public static VectorOffset CreateBookmarksVector(FlatBufferBuilder builder, Offset<Bookmark>[] data) { builder.StartVector(4, data.Length, 4); for (int i = data.Length - 1; i >= 0; i--) builder.AddOffset(data[i].Value); return builder.EndVector(); }
        public static VectorOffset CreateCommentariesVector(FlatBufferBuilder builder, Offset<Annotation>[] data) { builder.StartVector(4, data.Length, 4); for (int i = data.Length - 1; i >= 0; i--) builder.AddOffset(data[i].Value); return builder.EndVector(); }
        public static VectorOffset CreateInsertionsVector(FlatBufferBuilder builder, Offset<Annotation>[] data) { builder.StartVector(4, data.Length, 4); for (int i = data.Length - 1; i >= 0; i--) builder.AddOffset(data[i].Value); return builder.EndVector(); }
        public static Offset<Metadata> EndMetadata(FlatBufferBuilder builder) {
            int o = builder.EndTable();
            return new Offset<Metadata>(o);
        }
    }

    // Table: Recording (root type)
    public struct Recording : IFlatbufferObject {
        private Table __p;
        public ByteBuffer ByteBuffer => __p.bb;

        public static Recording GetRootAsRecording(ByteBuffer bb) => GetRootAsRecording(bb, new Recording());
        public static Recording GetRootAsRecording(ByteBuffer bb, Recording obj) => obj.__assign(bb.GetInt(bb.Position) + bb.Position, bb);
        public static bool RecordingBufferHasIdentifier(ByteBuffer bb) { return Table.__has_identifier(bb, "VRRC"); }

        public void __init(int i, ByteBuffer bb) { __p = new Table(i, bb); }
        public Recording __assign(int i, ByteBuffer bb) { __init(i, bb); return this; }

        public Metadata? Metadata { get { int o = __p.__offset(4); return o != 0 ? (Metadata?)new Metadata().__assign(__p.__indirect(o + __p.bb_pos), __p.bb) : null; } }
        public int FramesLength { get { int o = __p.__offset(6); return o != 0 ? __p.__vector_len(o) : 0; } }
        public Frame? Frames(int j) { int o = __p.__offset(6); return o != 0 ? (Frame?)new Frame().__assign(__p.__indirect(__p.__vector(o) + j * 4), __p.bb) : null; }
        public int AudioRecordingsLength { get { int o = __p.__offset(8); return o != 0 ? __p.__vector_len(o) : 0; } }
        public AudioChunk? AudioRecordings(int j) { int o = __p.__offset(8); return o != 0 ? (AudioChunk?)new AudioChunk().__assign(__p.__indirect(__p.__vector(o) + j * 4), __p.bb) : null; }

        public static Offset<Recording> CreateRecording(FlatBufferBuilder builder, Offset<Metadata> metadataOffset = default, VectorOffset framesOffset = default, VectorOffset audioRecordingsOffset = default) {
            builder.StartTable(3);
            AddAudioRecordings(builder, audioRecordingsOffset);
            AddFrames(builder, framesOffset);
            AddMetadata(builder, metadataOffset);
            return EndRecording(builder);
        }

        public static void StartRecording(FlatBufferBuilder builder) { builder.StartTable(3); }
        public static void AddMetadata(FlatBufferBuilder builder, Offset<Metadata> offset) { builder.AddOffset(0, offset.Value, 0); }
        public static void AddFrames(FlatBufferBuilder builder, VectorOffset offset) { builder.AddOffset(1, offset.Value, 0); }
        public static void AddAudioRecordings(FlatBufferBuilder builder, VectorOffset offset) { builder.AddOffset(2, offset.Value, 0); }
        public static VectorOffset CreateFramesVector(FlatBufferBuilder builder, Offset<Frame>[] data) { builder.StartVector(4, data.Length, 4); for (int i = data.Length - 1; i >= 0; i--) builder.AddOffset(data[i].Value); return builder.EndVector(); }
        public static VectorOffset CreateAudioRecordingsVector(FlatBufferBuilder builder, Offset<AudioChunk>[] data) { builder.StartVector(4, data.Length, 4); for (int i = data.Length - 1; i >= 0; i--) builder.AddOffset(data[i].Value); return builder.EndVector(); }
        public static Offset<Recording> EndRecording(FlatBufferBuilder builder) {
            int o = builder.EndTable();
            return new Offset<Recording>(o);
        }
        public static void FinishRecordingBuffer(FlatBufferBuilder builder, Offset<Recording> offset) { builder.Finish(offset.Value, "VRRC"); }
        public static void FinishSizePrefixedRecordingBuffer(FlatBufferBuilder builder, Offset<Recording> offset) { builder.FinishSizePrefixed(offset.Value, "VRRC"); }
    }
}
