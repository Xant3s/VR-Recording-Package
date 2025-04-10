using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.ObjectRecording {
    public class ObjectReplay {
        private Transform[] recordTransforms;

        public void SetRecordedTransforms(Transform[] transforms) {
            recordTransforms = transforms;
        }

        public void PlayKeyframe(MotionData motionData, int frameIndex) {
            if(recordTransforms == null) return;
            for(var i = 0; i < recordTransforms.Length; i++) {
                var recordTransform = recordTransforms[i];
                var keyframe = motionData.recordedObjectTrajectories[i].keyframes[frameIndex];
                recordTransform.position = keyframe.position;
                recordTransform.rotation = keyframe.rotation;
            }
        }
    }
}