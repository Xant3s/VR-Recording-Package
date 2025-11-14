using System.Collections.Generic;
using System.Linq;
using VRRecorder.Core;

namespace VRRecorder.Utils {
    public static class MotionDataUtils {
        public static bool CheckHasOverlap(Core.Commentary newCommentary, MotionData originalMotionData) {
            return GetOverlappingCommentaries(newCommentary, originalMotionData).Count > 0;
        }
        
        public static List<string> GetOverlappingCommentaries(Core.Commentary newCommentary, MotionData originalMotionData) {
            var overlappingCommentaries = new List<string>();
            var newCommentaryStart = newCommentary.timestamp;
            var newCommentaryEnd = newCommentaryStart + newCommentary.durationInSeconds;
            
            foreach(var commentary in originalMotionData.commentaries) {
                var existingCommentaryStart = commentary.timestamp;
                var existingCommentaryEnd = existingCommentaryStart + commentary.durationInSeconds;

                if(newCommentaryStart > existingCommentaryEnd || newCommentaryEnd < existingCommentaryStart)
                    continue; // No overlap

                overlappingCommentaries.Add(commentary.fileName);
            }
            return overlappingCommentaries;
        }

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

        public static List<float> GetAnnotationTimestamps(MotionData data) {
            var timestamps = new List<float>();
            
            foreach(var commentary in data.commentaries) {
                timestamps.Add(commentary.timestamp);
            }
            
            foreach(var insertion in data.insertions) {
                timestamps.Add(insertion.timestamp);
            }

            foreach(var bookmark in data.bookmarks) {
                timestamps.Add(bookmark.timestamp);
            }
            
            timestamps.Add(data.firstFrameTimestamp);
            timestamps.Add(data.lastFrameTimestamp);

            timestamps.Sort();
            return timestamps;
        }
    }
}