using System;
using System.Collections.Generic;
using System.Linq;
using VRRecorder.Core;

namespace VRRecorder.Utils {
    public static class MotionDataUtils {
        private const float epsilon = 0.0001f;


        /// <summary>
        /// Returns the effective clip length, accounting for commentaries that extend beyond the original recording.
        /// </summary>
        public static float GetEffectiveClipLength(MotionData motionData) {
            if(motionData == null) return 0;

            var effectiveLength = motionData.clipLengthInSeconds;

            if(motionData.commentaries != null) {
                foreach(var commentary in motionData.commentaries) {
                    var endTime = commentary.timestamp + commentary.durationInSeconds;
                    if(endTime > effectiveLength) {
                        effectiveLength = endTime;
                    }
                }
            }

            return effectiveLength;
        }

        
        public static bool CheckHasOverlap(Annotation newCommentary, MotionData originalMotionData) {
            return GetOverlappingCommentaries(newCommentary, originalMotionData).Count > 0;
        }
        
        public static List<string> GetOverlappingCommentaries(Annotation newCommentary, MotionData originalMotionData) {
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

        public static Annotation TryGetCommentaryThatStartsAtTimestamp(MotionData motionData, float timestamp) {
            if(motionData?.commentaries == null || motionData.commentaries.Count == 0) 
                return null;
            
            return motionData.commentaries.Find(commentary => Math.Abs(commentary.timestamp - timestamp) < epsilon);
        }
        
        public static Annotation TryGetInsertionThatStartsAtTimestamp(MotionData motionData, float timestamp) {
            if(motionData?.insertions == null || motionData.insertions.Count == 0) 
                return null;
            
            return motionData.insertions.Find(insertion => Math.Abs(insertion.timestamp - timestamp) < epsilon);
        }
        
        public static bool TimestampWithinAnyCommentary(MotionData motionData, float timestamp) {
            return TryGetCommentaryForTimestamp(motionData, timestamp) != null;
        }

        public static Annotation TryGetCommentaryForTimestamp(MotionData motionData, float timestamp) {
            if(motionData?.commentaries == null || motionData.commentaries.Count == 0) 
                return null;

            foreach(var commentary in motionData.commentaries) {
                var start = commentary.timestamp;
                var end = start + commentary.durationInSeconds;
                if(timestamp >= start && timestamp <= end) {
                    return commentary;
                }
            }
            
            return null;
        }

        public static int GetIndexForTimestamp(MotionData motionData, float timestamp) {
            var allTimestamps = GetAllGestureTimestamps(motionData);
            return allTimestamps.FindIndex(t => Math.Abs(t - timestamp) < epsilon);
        }
        
        public static float GetTimestampForIndex(MotionData motionData, int index) {
            var allTimestamps = GetAllGestureTimestamps(motionData);
            return allTimestamps[index];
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

        public static bool TryFindAnnotationTimestamp(MotionData data, float currentTimestamp, bool searchForward, out float annotationTimestamp) {
            annotationTimestamp = -1;
            var timestamps = GetAnnotationTimestamps(data);
            
            if(timestamps == null || timestamps.Count == 0) return false;

            if(searchForward) {
                foreach(var timestamp in timestamps) {
                    if(timestamp > currentTimestamp) {
                        annotationTimestamp = timestamp;
                        return true;
                    }
                }
            }
            else {
                for(var i = timestamps.Count - 1; i >= 0; i--) {
                    if(timestamps[i] < currentTimestamp) {
                        annotationTimestamp = timestamps[i];
                        return true;
                    }
                }
            }

            return false;
        }
    }
}