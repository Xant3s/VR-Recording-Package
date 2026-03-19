using System.Threading.Tasks;
using Google.FlatBuffers;

namespace VRRecorder.Binary {
    internal readonly struct WriteJob {
        public readonly FlatBufferBuilder builder;
        public readonly ChunkType type;
        public readonly TaskCompletionSource<bool> tcs;
        public readonly float timestamp;
        public readonly int frameCount;
        public readonly string streamId;
        public readonly bool hasEvents;
        public readonly float durationSeconds;

        public bool IsSync => tcs != null;

        public WriteJob(FlatBufferBuilder builder, ChunkType type,
            float timestamp = 0, int frameCount = 0, string streamId = null,
            bool hasEvents = false, float durationSeconds = 0) {
            this.builder = builder;
            this.type = type;
            this.timestamp = timestamp;
            this.frameCount = frameCount;
            this.streamId = streamId;
            this.hasEvents = hasEvents;
            this.durationSeconds = durationSeconds;
            tcs = null;
        }

        public WriteJob(TaskCompletionSource<bool> tcs) {
            builder = null;
            type = default;
            this.tcs = tcs;
            timestamp = 0;
            frameCount = 0;
            streamId = null;
            hasEvents = false;
            durationSeconds = 0;
        }
    }
}