namespace VRRecorder.Binary {
    /// <summary>
    /// Container for a batch of decoded frames. Designed for reuse via FrameBatchPool.
    /// The Frame objects inside are pre-allocated and reused across loads.
    /// </summary>
    public class ReplayFrameBatch {
        public VRRecorder.Core.Frame[] Frames;
        public int GlobalStartFrameIndex;
        public int FrameCount;

        public ReplayFrameBatch(int capacity) {
            Frames = new VRRecorder.Core.Frame[capacity];
            for (var i = 0; i < capacity; i++)
                Frames[i] = new VRRecorder.Core.Frame();
            GlobalStartFrameIndex = -1;
            FrameCount = 0;
        }

        public void Clear() {
            GlobalStartFrameIndex = -1;
            FrameCount = 0;
        }
    }
}
