using System.Collections.Generic;
using VRRecorder.Core;

namespace VRRecorder.Utils {
    public static class MotionDataUtils {
        // Return the trajectory that has more keyframes. They should either have the same number of keyframes or one of them should have 0.
        public static List<HandKeyframe> GetEitherValidTrajectory(MotionData motionData) {
            if(motionData.leftHandTrajectory?.Count > motionData.rightHandTrajectory?.Count) {
                return motionData.leftHandTrajectory;
            }
            return motionData.rightHandTrajectory;
        }
    }
}