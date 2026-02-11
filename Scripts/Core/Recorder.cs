using UnityEngine;
using VRRecorder.Core;

namespace Core {
    public abstract class Recorder : MonoBehaviour {
        public virtual void StartRecording(MotionData motionData) {}
        
        /// <summary>
        /// Start recording with streaming support. Default forwards to non-streaming overload.
        /// </summary>
        public virtual void StartRecording(MotionData motionData, VRRecorder.Binary.StreamingRecordingWriter writer) {
            StartRecording(motionData);
        }
        
        public virtual void RecordFrame(MotionData motionData, Frame frame, float timestamp) {}
        public virtual void StopRecording(MotionData motionData) {}
    }
    

    public abstract class Player : MonoBehaviour {
        public virtual void Init(MotionData data) {}
        
        public virtual void StartReplay(MotionData motionData) {}

        public virtual void Pause() {}
        
        public virtual void EvaluateNextKeyframe(MotionData motionData, int currentFrameIndex) {}

        public virtual void PlayNextKeyframe(MotionData motionData, int currentFrameIndex) { }

        public virtual void EvaluateKeyframeAtIndex(MotionData motionData, int frameIndex) {}
        
        public virtual void JumpToKeyframeAtIndex(MotionData motionData, int targetFrameIndex, int frameIndexBeforeJumping) {}
        
        public virtual void StopReplay() {}
    }
}