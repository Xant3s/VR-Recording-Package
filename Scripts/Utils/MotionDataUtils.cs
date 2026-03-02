using System;
using System.Collections.Generic;
using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.Utils {
    public static class MotionDataUtils {
        private const float epsilon = 0.0001f;


        /// <summary>
        /// Returns the effective clip length, accounting for commentaries that extend beyond the original recording.
        /// </summary>
        public static float GetEffectiveClipLength(Metadata metadata) {
            if(metadata == null) return 0;

            var effectiveLength = metadata.clipLengthInSeconds;

            if(metadata.commentaries != null) {
                foreach(var commentary in metadata.commentaries) {
                    var endTime = commentary.timestamp + commentary.durationInSeconds;
                    if(endTime > effectiveLength) {
                        effectiveLength = endTime;
                    }
                }
            }

            return effectiveLength;
        }

        
        public static bool CheckHasOverlap(Annotation newCommentary, Metadata originalMetadata) {
            return GetOverlappingCommentaries(newCommentary, originalMetadata).Count > 0;
        }
        
        public static List<string> GetOverlappingCommentaries(Annotation newCommentary, Metadata originalMetadata) {
            var overlappingCommentaries = new List<string>();
            var newCommentaryStart = newCommentary.timestamp;
            var newCommentaryEnd = newCommentaryStart + newCommentary.durationInSeconds;
            
            foreach(var commentary in originalMetadata.commentaries) {
                var existingCommentaryStart = commentary.timestamp;
                var existingCommentaryEnd = existingCommentaryStart + commentary.durationInSeconds;

                if(newCommentaryStart > existingCommentaryEnd || newCommentaryEnd < existingCommentaryStart)
                    continue; // No overlap

                overlappingCommentaries.Add(commentary.fileName);
            }
            return overlappingCommentaries;
        }

        public static Annotation TryGetCommentaryThatStartsAtTimestamp(Metadata metadata, float timestamp) {
            if(metadata?.commentaries == null || metadata.commentaries.Count == 0) 
                return null;
            
            return metadata.commentaries.Find(commentary => Math.Abs(commentary.timestamp - timestamp) < epsilon);
        }
        
        public static Annotation TryGetInsertionThatStartsAtTimestamp(Metadata metadata, float timestamp) {
            if(metadata?.insertions == null || metadata.insertions.Count == 0) 
                return null;
            
            return metadata.insertions.Find(insertion => Math.Abs(insertion.timestamp - timestamp) < epsilon);
        }
        
        public static bool TimestampWithinAnyCommentary(Metadata metadata, float timestamp) {
            return TryGetCommentaryForTimestamp(metadata, timestamp) != null;
        }

        public static Annotation TryGetCommentaryForTimestamp(Metadata metadata, float timestamp) {
            if(metadata?.commentaries == null || metadata.commentaries.Count == 0) 
                return null;

            foreach(var commentary in metadata.commentaries) {
                var start = commentary.timestamp;
                var end = start + commentary.durationInSeconds;
                if(timestamp >= start && timestamp <= end) {
                    return commentary;
                }
            }
            
            return null;
        }

        public static int GetIndexForTimestamp(Metadata metadata, float timestamp) {
            if (metadata.framesPerSecond <= 0) return 0;
            return Mathf.RoundToInt(timestamp * metadata.framesPerSecond);
        }
        
        public static float GetTimestampForIndex(Metadata metadata, int index) {
            if (metadata.framesPerSecond > 0)
                return index / (float)metadata.framesPerSecond;
            return 0;
        }

        public static List<float> GetAnnotationTimestamps(Metadata data) {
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

        public static bool TryFindAnnotationTimestamp(Metadata data, float currentTimestamp, bool searchForward, out float annotationTimestamp) {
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