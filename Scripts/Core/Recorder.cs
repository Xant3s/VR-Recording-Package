using UnityEngine;
using VRRecorder.Core;

namespace Core {
    public abstract class Recorder : MonoBehaviour {
        public virtual void StartRecording(MotionData motionData) {}
        public virtual void RecordFrame(MotionData motionData, float timestamp) {}
        public virtual void StopRecording(MotionData motionData) {}
    }
    

    public abstract class Player : MonoBehaviour {
        public virtual void Init(MotionData data) {}
        
        public virtual void StartReplay(MotionData motionData) {}

        public virtual void Pause() {}

        public virtual void PlayNextKeyframe(MotionData motionData, int currentFrameIndex) { }

        public virtual void PlayNextKeyframeAtTimestamp(MotionData motionData, float currentTimestamp) { }
        
        public virtual void JumpToKeyframeAtTimestamp(MotionData motionData, float targetTimestamp) {}
        
        public virtual void JumpToKeyframeAtIndex(MotionData motionData, int targetFrameIndex, int frameIndexBeforeJumping) {}
        
        public virtual void StopReplay() {}
    }
}