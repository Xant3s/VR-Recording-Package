using UnityEngine;
using VRRecorder.Core;
using Keyframe = VRRecorder.Core.Keyframe;

namespace VRRecorder.ObjectRecording {
    public class ObjectReplay : MonoBehaviour {
        private ObjectRecorder objectRecorder;
        private MotionData motionData;
        private int[] lastPlayedKeyframeIndices;


        private void Awake() {
            objectRecorder = FindObjectOfType<ObjectRecorder>();
        }

        public void Init(MotionData motionData) {
            this.motionData = motionData;
            lastPlayedKeyframeIndices = new int[motionData.recordedObjectTrajectories.Count];
            for(var i = 0; i < motionData.recordedObjectTrajectories.Count; i++) {
                lastPlayedKeyframeIndices[i] = -1;
            }
        }
        
        public void PlayNextFrame(float currentTimestamp) {
            if(objectRecorder?.recordTransforms == null) return;

            for(var i = 0; i < motionData.recordedObjectTrajectories.Count; i++) {
                UpdateTrajectoryAtTime(i, currentTimestamp);
            }
        }

        private void UpdateTrajectoryAtTime(int trajectoryIndex, float currentTimestamp) {
            var trajectory = motionData.recordedObjectTrajectories[trajectoryIndex];
            var lastKeyframeIndex = lastPlayedKeyframeIndices[trajectoryIndex];
            if(HasNextKeyframe(trajectory, lastKeyframeIndex, currentTimestamp)) {
                lastPlayedKeyframeIndices[trajectoryIndex]++;
                var keyframe = trajectory.keyframes[lastPlayedKeyframeIndices[trajectoryIndex]];
                ApplyKeyframeToScene(trajectory, keyframe);
            }
        }

        private static bool HasNextKeyframe(Trajectory trajectory, int lastIndex, float currentTimestamp) {
            return lastIndex + 1 < trajectory.keyframes.Count &&
                   trajectory.keyframes[lastIndex + 1].timestamp <= currentTimestamp;
        }

        private void ApplyKeyframeToScene(Trajectory trajectory, Keyframe keyframe) {
            var transformFoundInScene = objectRecorder.recordTransforms.TryGetValue(trajectory.transformId, out var recordTransform);
            if(!transformFoundInScene) return;
            recordTransform.position = keyframe.position;
            recordTransform.rotation = keyframe.rotation;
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