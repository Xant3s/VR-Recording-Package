using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.ObjectRecording {
    public class ObjectReplay : MonoBehaviour {
        private ObjectRecorder objectRecorder;
        private MotionData motionData;
        private int[] lastPlayedTrajectoryIndices;


        private void Awake() {
            objectRecorder = FindObjectOfType<ObjectRecorder>();
        }

        public void Init(MotionData motionData) {
            this.motionData = motionData;
            lastPlayedTrajectoryIndices = new int[motionData.recordedObjectTrajectories.Count];
            for(var i = 0; i < lastPlayedTrajectoryIndices.Length; i++) {
                lastPlayedTrajectoryIndices[i] = -1;
            }
        }
        
        public void PlayNextFrame(float currentTimestamp) {
            if(objectRecorder?.recordTransforms == null) return;

            for(var i = 0; i < motionData.recordedObjectTrajectories.Count; i++) {
                var trajectory = motionData.recordedObjectTrajectories[i];
                var lastIndex = lastPlayedTrajectoryIndices[i];
                if(lastIndex + 1 < trajectory.keyframes.Count &&
                   trajectory.keyframes[lastIndex + 1].timestamp <= currentTimestamp) {
                    lastPlayedTrajectoryIndices[i]++;
                    var keyframe = trajectory.keyframes[lastPlayedTrajectoryIndices[i]];
                    var transformFoundInScene =
                        objectRecorder.recordTransforms.TryGetValue(trajectory.transformId, out var recordTransform);
                    if(!transformFoundInScene) continue;
                    recordTransform.position = keyframe.position;
                    recordTransform.rotation = keyframe.rotation;
                }
            }
        }

        public void PlayKeyframe(int frameIndex) {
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