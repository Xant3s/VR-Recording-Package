using VRRecorder.Core;

namespace Core {
    public abstract class Recorder {
        public virtual void StartRecording(MotionData motionData) {}
        public virtual void RecordFrame(MotionData motionData, float timestamp) {}
        public virtual void StopRecording(MotionData motionData) {}
    }
}