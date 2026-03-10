using System.Threading.Tasks;
using Google.FlatBuffers;

namespace VRRecorder.Binary {
    internal readonly struct WriteJob {
        public readonly FlatBufferBuilder builder;
        public readonly ChunkType type;
        public readonly TaskCompletionSource<bool> tcs;

        public bool IsSync => tcs != null;

        public WriteJob(FlatBufferBuilder builder, ChunkType type) {
            this.builder = builder;
            this.type = type;
            tcs = null;
        }

        public WriteJob(TaskCompletionSource<bool> tcs) {
            builder = null;
            type = default;
            this.tcs = tcs;
        }
    }
}