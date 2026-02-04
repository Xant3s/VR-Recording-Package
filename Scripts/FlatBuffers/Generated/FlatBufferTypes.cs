// Hand-written FlatBuffers struct/table classes for VR Recording
// Based on flatc-generated code patterns

using Google.FlatBuffers;

namespace VRRecorder.Binary {

    // Struct: Vec3 (12 bytes, inline)
    public struct Vec3 : IFlatbufferObject {
        private Struct __p;
        public ByteBuffer ByteBuffer => __p.bb;

        public void __init(int pos, ByteBuffer bb) { __p = new Struct(pos, bb); }
        public Vec3 __assign(int pos, ByteBuffer bb) { __init(pos, bb); return this; }

        public float X => __p.bb.GetFloat(__p.bb_pos + 0);
        public float Y => __p.bb.GetFloat(__p.bb_pos + 4);
        public float Z => __p.bb.GetFloat(__p.bb_pos + 8);

        public static int CreateVec3(FlatBufferBuilder builder, float x, float y, float z) {
            builder.Prep(4, 12);
            builder.PutFloat(z);
            builder.PutFloat(y);
            builder.PutFloat(x);
            return builder.Offset;
        }
    }

    // Struct: Quat (16 bytes, inline)
    public struct Quat : IFlatbufferObject {
        private Struct __p;
        public ByteBuffer ByteBuffer => __p.bb;

        public void __init(int pos, ByteBuffer bb) { __p = new Struct(pos, bb); }
        public Quat __assign(int pos, ByteBuffer bb) { __init(pos, bb); return this; }

        public float X => __p.bb.GetFloat(__p.bb_pos + 0);
        public float Y => __p.bb.GetFloat(__p.bb_pos + 4);
        public float Z => __p.bb.GetFloat(__p.bb_pos + 8);
        public float W => __p.bb.GetFloat(__p.bb_pos + 12);

        public static int CreateQuat(FlatBufferBuilder builder, float x, float y, float z, float w) {
            builder.Prep(4, 16);
            builder.PutFloat(w);
            builder.PutFloat(z);
            builder.PutFloat(y);
            builder.PutFloat(x);
            return builder.Offset;
        }
    }

    // Table: HandData
    public struct HandData : IFlatbufferObject {
        private Table __p;
        public ByteBuffer ByteBuffer => __p.bb;

        public static HandData GetRootAsHandData(ByteBuffer bb) => GetRootAsHandData(bb, new HandData());
        public static HandData GetRootAsHandData(ByteBuffer bb, HandData obj) => obj.__assign(bb.GetInt(bb.Position) + bb.Position, bb);

        public void __init(int i, ByteBuffer bb) { __p = new Table(i, bb); }
        public HandData __assign(int i, ByteBuffer bb) { __init(i, bb); return this; }

        public Vec3 Position {
            get {
                int o = __p.__offset(4);
                return o != 0 ? new Vec3().__assign(o + __p.bb_pos, __p.bb) : default;
            }
        }

        public Quat Rotation {
            get {
                int o = __p.__offset(6);
                return o != 0 ? new Quat().__assign(o + __p.bb_pos, __p.bb) : default;
            }
        }

        public AnimationType Animation { get { int o = __p.__offset(8); return o != 0 ? (AnimationType)__p.bb.Get(o + __p.bb_pos) : AnimationType.Open; } }

        public static Offset<HandData> CreateHandData(FlatBufferBuilder builder,
            float posX, float posY, float posZ,
            float rotX, float rotY, float rotZ, float rotW,
            AnimationType animation = AnimationType.Open) {
            builder.StartTable(3);
            AddRotation(builder, rotX, rotY, rotZ, rotW);
            AddPosition(builder, posX, posY, posZ);
            AddAnimation(builder, animation);
            return EndHandData(builder);
        }

        public static void StartHandData(FlatBufferBuilder builder) { builder.StartTable(3); }
        public static void AddPosition(FlatBufferBuilder builder, float x, float y, float z) { builder.Prep(4, 12); builder.PutFloat(z); builder.PutFloat(y); builder.PutFloat(x); builder.Slot(0); }
        public static void AddRotation(FlatBufferBuilder builder, float x, float y, float z, float w) { builder.Prep(4, 16); builder.PutFloat(w); builder.PutFloat(z); builder.PutFloat(y); builder.PutFloat(x); builder.Slot(1); }
        public static void AddAnimation(FlatBufferBuilder builder, AnimationType animation) { builder.AddByte(2, (byte)animation, 0); }
        public static Offset<HandData> EndHandData(FlatBufferBuilder builder) {
            int o = builder.EndTable();
            return new Offset<HandData>(o);
        }
    }

    // Table: ObjectData
    public struct ObjectData : IFlatbufferObject {
        private Table __p;
        public ByteBuffer ByteBuffer => __p.bb;

        public void __init(int i, ByteBuffer bb) { __p = new Table(i, bb); }
        public ObjectData __assign(int i, ByteBuffer bb) { __init(i, bb); return this; }

        public string TransformId { get { int o = __p.__offset(4); return o != 0 ? __p.__string(o + __p.bb_pos) : null; } }

        public Vec3 Position {
            get {
                int o = __p.__offset(6);
                return o != 0 ? new Vec3().__assign(o + __p.bb_pos, __p.bb) : default;
            }
        }

        public Quat Rotation {
            get {
                int o = __p.__offset(8);
                return o != 0 ? new Quat().__assign(o + __p.bb_pos, __p.bb) : default;
            }
        }

        public static Offset<ObjectData> CreateObjectData(FlatBufferBuilder builder, StringOffset transformIdOffset,
            float posX, float posY, float posZ,
            float rotX, float rotY, float rotZ, float rotW) {
            builder.StartTable(3);
            AddRotation(builder, rotX, rotY, rotZ, rotW);
            AddPosition(builder, posX, posY, posZ);
            AddTransformId(builder, transformIdOffset);
            return EndObjectData(builder);
        }

        public static void StartObjectData(FlatBufferBuilder builder) { builder.StartTable(3); }
        public static void AddTransformId(FlatBufferBuilder builder, StringOffset offset) { builder.AddOffset(0, offset.Value, 0); }
        public static void AddPosition(FlatBufferBuilder builder, float x, float y, float z) { builder.Prep(4, 12); builder.PutFloat(z); builder.PutFloat(y); builder.PutFloat(x); builder.Slot(1); }
        public static void AddRotation(FlatBufferBuilder builder, float x, float y, float z, float w) { builder.Prep(4, 16); builder.PutFloat(w); builder.PutFloat(z); builder.PutFloat(y); builder.PutFloat(x); builder.Slot(2); }
        public static Offset<ObjectData> EndObjectData(FlatBufferBuilder builder) {
            int o = builder.EndTable();
            return new Offset<ObjectData>(o);
        }
    }

    // Table: EventData
    public struct EventData : IFlatbufferObject {
        private Table __p;
        public ByteBuffer ByteBuffer => __p.bb;

        public void __init(int i, ByteBuffer bb) { __p = new Table(i, bb); }
        public EventData __assign(int i, ByteBuffer bb) { __init(i, bb); return this; }

        public string EventId { get { int o = __p.__offset(4); return o != 0 ? __p.__string(o + __p.bb_pos) : null; } }
        public int ParametersLength { get { int o = __p.__offset(6); return o != 0 ? __p.__vector_len(o) : 0; } }
        public string Parameters(int j) { int o = __p.__offset(6); return o != 0 ? __p.__string(__p.__vector(o) + j * 4) : null; }

        public static Offset<EventData> CreateEventData(FlatBufferBuilder builder, StringOffset eventIdOffset, VectorOffset parametersOffset = default) {
            builder.StartTable(2);
            AddParameters(builder, parametersOffset);
            AddEventId(builder, eventIdOffset);
            return EndEventData(builder);
        }

        public static void StartEventData(FlatBufferBuilder builder) { builder.StartTable(2); }
        public static void AddEventId(FlatBufferBuilder builder, StringOffset offset) { builder.AddOffset(0, offset.Value, 0); }
        public static void AddParameters(FlatBufferBuilder builder, VectorOffset offset) { builder.AddOffset(1, offset.Value, 0); }
        public static VectorOffset CreateParametersVector(FlatBufferBuilder builder, StringOffset[] data) { builder.StartVector(4, data.Length, 4); for (int i = data.Length - 1; i >= 0; i--) builder.AddOffset(data[i].Value); return builder.EndVector(); }
        public static Offset<EventData> EndEventData(FlatBufferBuilder builder) {
            int o = builder.EndTable();
            return new Offset<EventData>(o);
        }
    }

    // Table: Frame
    public struct Frame : IFlatbufferObject {
        private Table __p;
        public ByteBuffer ByteBuffer => __p.bb;

        public void __init(int i, ByteBuffer bb) { __p = new Table(i, bb); }
        public Frame __assign(int i, ByteBuffer bb) { __init(i, bb); return this; }

        public float Timestamp { get { int o = __p.__offset(4); return o != 0 ? __p.bb.GetFloat(o + __p.bb_pos) : 0f; } }
        public HandData? LeftHand { get { int o = __p.__offset(6); return o != 0 ? (HandData?)new HandData().__assign(__p.__indirect(o + __p.bb_pos), __p.bb) : null; } }
        public HandData? RightHand { get { int o = __p.__offset(8); return o != 0 ? (HandData?)new HandData().__assign(__p.__indirect(o + __p.bb_pos), __p.bb) : null; } }
        public int ObjectsLength { get { int o = __p.__offset(10); return o != 0 ? __p.__vector_len(o) : 0; } }
        public ObjectData? Objects(int j) { int o = __p.__offset(10); return o != 0 ? (ObjectData?)new ObjectData().__assign(__p.__indirect(__p.__vector(o) + j * 4), __p.bb) : null; }
        public int EventsLength { get { int o = __p.__offset(12); return o != 0 ? __p.__vector_len(o) : 0; } }
        public EventData? Events(int j) { int o = __p.__offset(12); return o != 0 ? (EventData?)new EventData().__assign(__p.__indirect(__p.__vector(o) + j * 4), __p.bb) : null; }

        public static Offset<Frame> CreateFrame(FlatBufferBuilder builder, float timestamp, Offset<HandData> leftHand = default, Offset<HandData> rightHand = default, VectorOffset objects = default, VectorOffset events = default) {
            builder.StartTable(5);
            AddEvents(builder, events);
            AddObjects(builder, objects);
            AddRightHand(builder, rightHand);
            AddLeftHand(builder, leftHand);
            AddTimestamp(builder, timestamp);
            return EndFrame(builder);
        }

        public static void StartFrame(FlatBufferBuilder builder) { builder.StartTable(5); }
        public static void AddTimestamp(FlatBufferBuilder builder, float timestamp) { builder.AddFloat(0, timestamp, 0f); }
        public static void AddLeftHand(FlatBufferBuilder builder, Offset<HandData> offset) { builder.AddOffset(1, offset.Value, 0); }
        public static void AddRightHand(FlatBufferBuilder builder, Offset<HandData> offset) { builder.AddOffset(2, offset.Value, 0); }
        public static void AddObjects(FlatBufferBuilder builder, VectorOffset offset) { builder.AddOffset(3, offset.Value, 0); }
        public static void AddEvents(FlatBufferBuilder builder, VectorOffset offset) { builder.AddOffset(4, offset.Value, 0); }
        public static VectorOffset CreateObjectsVector(FlatBufferBuilder builder, Offset<ObjectData>[] data) { builder.StartVector(4, data.Length, 4); for (int i = data.Length - 1; i >= 0; i--) builder.AddOffset(data[i].Value); return builder.EndVector(); }
        public static VectorOffset CreateEventsVector(FlatBufferBuilder builder, Offset<EventData>[] data) { builder.StartVector(4, data.Length, 4); for (int i = data.Length - 1; i >= 0; i--) builder.AddOffset(data[i].Value); return builder.EndVector(); }
        public static Offset<Frame> EndFrame(FlatBufferBuilder builder) {
            int o = builder.EndTable();
            return new Offset<Frame>(o);
        }
    }
}
