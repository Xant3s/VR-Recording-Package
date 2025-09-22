using System.Collections.Generic;
using System.Linq;
using VRRecorder.Core;

namespace VRRecorder.Utils {
    public static class MotionDataUtils {
        public static List<float> GetAllGestureTimestamps(MotionData motionData) {
            var eitherTrajectory = GetEitherValidTrajectory(motionData);
            var availableTimestamps = eitherTrajectory.Select(keyframe => keyframe.timestamp).ToList();
            return availableTimestamps;
        }

        public static IEnumerable<float> GetAllTimestamps(MotionData motionData) {
            var longestCollection = new List<IEnumerable<float>> {
                motionData.leftHandTrajectory?.Select(x => x.timestamp),
                motionData.rightHandTrajectory?.Select(x => x.timestamp),
                motionData.recordedObjectTrajectories?.SelectMany(x => x.keyframes.Select(k => k.timestamp)),
                motionData.eventKeyframes?.Select(x => x.timestamp),
                motionData.bookmarks?.Select(x => x.timestamp)
            }.OrderByDescending(x => x?.Count() ?? 0)
             .FirstOrDefault() ?? new List<float>();

            return longestCollection;
        }
        
        // Return the trajectory that has more keyframes. They should either have the same number of keyframes or one of them should have 0.
        public static List<HandKeyframe> GetEitherValidTrajectory(MotionData motionData) {
            if(motionData.leftHandTrajectory?.Count > motionData.rightHandTrajectory?.Count) {
                return motionData.leftHandTrajectory;
            }
            return motionData.rightHandTrajectory;
        }
    }
}