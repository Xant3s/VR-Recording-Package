using System;
using System.Collections.Generic;
using VRRecorder.Core;

namespace VRRecorder.Utils {
    public static class MetadataUtils {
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

                overlappingCommentaries.Add(commentary.streamId);
            }

            return overlappingCommentaries;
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

        public static float GetTimestampForIndex(Metadata metadata, int index) {
            if(metadata.framesPerSecond > 0)
                return index / (float)metadata.framesPerSecond;
            return 0;
        }

        public static List<float> GetAnnotationTimestamps(Metadata metadata) {
            var timestamps = new List<float>();

            foreach(var commentary in metadata.commentaries) {
                timestamps.Add(commentary.timestamp);
            }

            foreach(var insertion in metadata.insertions) {
                timestamps.Add(insertion.timestamp);
            }

            foreach(var bookmark in metadata.bookmarks) {
                timestamps.Add(bookmark.timestamp);
            }

            timestamps.Add(metadata.firstFrameTimestamp);
            timestamps.Add(GetEffectiveClipLength(metadata));

            timestamps.Sort();
            return timestamps;
        }

        public static bool TryFindAnnotationTimestamp(Metadata metadata, float currentTimestamp, bool searchForward, out float annotationTimestamp) {
            annotationTimestamp = -1;
            var timestamps = GetAnnotationTimestamps(metadata);

            if(timestamps == null || timestamps.Count == 0) return false;

            if(searchForward) {
                var index = AlgorithmUtils.UpperBound(timestamps, currentTimestamp);
                if(index < timestamps.Count) {
                    annotationTimestamp = timestamps[index];
                    return true;
                }
            }
            else {
                var index = AlgorithmUtils.LowerBound(timestamps, currentTimestamp);
                if(index > 0) {
                    annotationTimestamp = timestamps[index - 1];
                    return true;
                }
            }

            return false;
        }
    }
}