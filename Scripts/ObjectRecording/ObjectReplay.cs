using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.ObjectRecording {
    public class ObjectReplay : MonoBehaviour {
        private ObjectRecorder objectRecorder;

        
        private void Awake() {
            objectRecorder = FindObjectOfType<ObjectRecorder>();
        }

        public void PlayKeyframe(MotionData motionData, int frameIndex) {
            if(objectRecorder?.recordTransforms == null) return;
            for(var i = 0; i < objectRecorder.recordTransforms.Length; i++) {
                var recordTransform = objectRecorder.recordTransforms[i];
                var keyframe = motionData.recordedObjectTrajectories[i].keyframes[frameIndex];
                recordTransform.position = keyframe.position;
                recordTransform.rotation = keyframe.rotation;
            }
        }
    }
}