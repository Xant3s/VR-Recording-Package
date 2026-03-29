using System.Collections.Generic;

namespace VRRecorder.Binary {
    /// <summary>
    /// Container for a batch of decoded frames. Designed for reuse via FrameBatchPool.
    /// The Frame objects inside are pre-allocated and reused across loads.
    /// </summary>
    public class ReplayFrameBatch {
        public readonly VRRecorder.Core.Frame[] frames;
        public int globalStartFrameIndex;
        public int frameCount;
        private const int initialObjectCapacity = 32;
        private const int initialEventCapacity = 4;
        

        public ReplayFrameBatch(int capacity) {
            frames = new VRRecorder.Core.Frame[capacity];
            for(var i = 0; i < capacity; i++) {
                frames[i] = new VRRecorder.Core.Frame {
                    objects = new List<Core.ObjectKeyframe>(initialObjectCapacity),
                    events = new List<Core.Event>(initialEventCapacity)
                };
            }
            globalStartFrameIndex = -1;
            frameCount = 0;
        }

        public void Clear() {
            globalStartFrameIndex = -1;
            frameCount = 0;
        }
    }
}