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

        private static List<HandKeyframe> GetEitherValidTrajectory(MotionData motionData) {
            if(motionData.leftHandTrajectory?.Count > motionData.rightHandTrajectory?.Count) {
                return motionData.leftHandTrajectory;
            }
            return motionData.rightHandTrajectory;
        }
    }
}