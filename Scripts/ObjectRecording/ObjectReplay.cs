using Core;
using VRRecorder.Core;

namespace VRRecorder.ObjectRecording {
    public class ObjectReplay : Player {
        private ObjectRecorder objectRecorder;


        private void Awake() {
            objectRecorder = FindObjectOfType<ObjectRecorder>();
        }

        public override void PlayNextKeyframe(MotionData motionData, int currentFrameIndex) {
            if(objectRecorder?.recordTransforms == null) return;
            ApplyObjectsFromFrame(motionData, currentFrameIndex);
        }

        public override void JumpToKeyframeAtIndex(MotionData motionData, int targetFrameIndex, int frameIndexBeforeJumping) {
            if(objectRecorder?.recordTransforms == null) return;
            ApplyObjectsFromFrame(motionData, targetFrameIndex);
        }

        private void ApplyObjectsFromFrame(MotionData motionData, int frameIndex) {
            if(frameIndex < 0 || frameIndex >= motionData.frames.Count) return;
            var frame = motionData.frames[frameIndex];
            if(frame == null || frame.objects == null) return;

            foreach(var obj in frame.objects) {
                if(objectRecorder.recordTransforms.TryGetValue(obj.transformId, out var recordTransform)) {
                    recordTransform.position = obj.position;
                    recordTransform.rotation = obj.rotation;
                }
            }
        }
    }
}
