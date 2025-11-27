using System;
using Core;
using VRRecorder.Core;
using Keyframe = VRRecorder.Core.Keyframe;

namespace VRRecorder.ObjectRecording {
    public class ObjectReplay : Player {
        private ObjectRecorder objectRecorder;
        private MotionData motionData;
        private int[] lastPlayedKeyframeIndices;


        private void Awake() {
            objectRecorder = FindObjectOfType<ObjectRecorder>();
        }
        
        public override void StartReplay(MotionData motionData) {
            this.motionData = motionData;
            lastPlayedKeyframeIndices = new int[motionData.recordedObjectTrajectories.Count];
            Array.Fill(lastPlayedKeyframeIndices, -1);
        }
        
        public override void JumpToKeyframeAtTimestamp(MotionData _, float targetTimestamp) {
            if(objectRecorder?.recordTransforms == null) return;
            
            for(var i = 0; i < motionData.recordedObjectTrajectories.Count; i++) {
                PlayKeyframeAtTimeForTrajectory(i, targetTimestamp);
            }
        }

        public override void PlayNextKeyframeAtTimestamp(MotionData _, float currentTimestamp) {
            if(objectRecorder?.recordTransforms == null) return;

            for(var i = 0; i < motionData.recordedObjectTrajectories.Count; i++) {
                PlayNextFrameForTrajectory(i, currentTimestamp);
            }
        }

        private void PlayNextFrameForTrajectory(int trajectoryIndex, float currentTimestamp) {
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
        
        private void PlayKeyframeAtTimeForTrajectory(int i, float targetTimestamp) {
            var trajectory = motionData.recordedObjectTrajectories[i];
            var keyframeIndex = BinarySearchTrajectory(trajectory, targetTimestamp, 0, trajectory.keyframes.Count - 1, -1);
            var keyframe = trajectory.keyframes[keyframeIndex];
            lastPlayedKeyframeIndices[i] = keyframeIndex - 1;
            ApplyKeyframeToScene(trajectory, keyframe);
        }

        private int BinarySearchTrajectory(Trajectory trajectory, float targetTimestamp, int low, int high, int bestSoFar) {
            if(low > high) return bestSoFar;
            
            var mid = (low + high) / 2;
            var keyframe = trajectory.keyframes[mid];

            if(keyframe.timestamp <= targetTimestamp) {
                // Candidate found, search to the right for later ones.
                return BinarySearchTrajectory(trajectory, targetTimestamp, mid + 1, high, mid);
            }

            // Too far ahead, search to the left.
            return BinarySearchTrajectory(trajectory, targetTimestamp, low, mid - 1, bestSoFar);
        }
    }
}