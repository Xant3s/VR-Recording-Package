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
            
            foreach(var trajectory in motionData.recordedObjectTrajectories) {
                var keyframe = trajectory.keyframes[frameIndex];
                var transformFoundInScene = objectRecorder.recordTransforms.TryGetValue(trajectory.transformId, out var recordTransform);
                if(!transformFoundInScene) continue;
                recordTransform.position = keyframe.position;
                recordTransform.rotation = keyframe.rotation;
            }
        }
    }
}