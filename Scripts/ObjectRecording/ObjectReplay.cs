using System;
using Core;
using VRRecorder.Core;
using VRRecorder.Utils;
using Keyframe = VRRecorder.Core.Keyframe;

namespace VRRecorder.ObjectRecording {
    public class ObjectReplay : Player {
        private ObjectRecorder objectRecorder;
        private MotionData motionData;
        private int[] lastPlayedKeyframeIndices;


        private void Awake() {
            objectRecorder = FindObjectOfType<ObjectRecorder>();
        }
        
        public override void Init(MotionData data) {
            motionData = data;
            lastPlayedKeyframeIndices = new int[data.recordedObjectTrajectories.Count];
            Array.Fill(lastPlayedKeyframeIndices, -1);
        }

        public override void PlayNextKeyframe(MotionData _, int currentFrameIndex) {
            if(objectRecorder?.recordTransforms == null) return;

            var timestamp = MotionDataUtils.GetTimestampForIndex(motionData, currentFrameIndex);
            
            for(var i = 0; i < motionData.recordedObjectTrajectories.Count; i++) {
                PlayNextFrameForTrajectory(i, timestamp);
            }
        }

        public override void JumpToKeyframeAtIndex(MotionData _, int targetFrameIndex, int frameIndexBeforeJumping) {
            if(objectRecorder?.recordTransforms == null) return;

            var timestamp = MotionDataUtils.GetTimestampForIndex(motionData, targetFrameIndex);
            
            for(var i = 0; i < motionData.recordedObjectTrajectories.Count; i++) {
                PlayKeyframeAtTimeForTrajectory(i, timestamp);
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