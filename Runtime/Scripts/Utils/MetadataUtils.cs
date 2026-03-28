using System;
using System.Collections.Generic;
using VRRecorder.Core;

namespace VRRecorder.Utils {
    public static class MetadataUtils {
        private const float epsilon = 0.0001f;


        /// <summary>
        /// Returns the effective clip length, accounting for voiceovers that extend beyond the original recording.
        /// </summary>
        public static float GetEffectiveClipLength(Metadata metadata) {
            if(metadata == null) return 0;

            var effectiveLength = metadata.clipLengthInSeconds;

            if(metadata.Voiceovers != null) {
                foreach(var voiceover in metadata.Voiceovers) {
                    var endTime = voiceover.timestamp + voiceover.durationInSeconds;
                    if(endTime > effectiveLength) {
                        effectiveLength = endTime;
                    }
                }
            }

            return effectiveLength;
        }

        public static bool CheckHasOverlap(Annotation newVoiceover, Metadata originalMetadata) {
            return GetOverlappingVoiceovers(newVoiceover, originalMetadata).Count > 0;
        }

        public static List<string> GetOverlappingVoiceovers(Annotation newVoiceover, Metadata originalMetadata) {
            var overlappingVoiceovers = new List<string>();
            var newVoiceoverStart = newVoiceover.timestamp;
            var newVoiceoverEnd = newVoiceoverStart + newVoiceover.durationInSeconds;

            foreach(var voiceover in originalMetadata.Voiceovers) {
                var existingVoiceoverStart = voiceover.timestamp;
                var existingVoiceoverEnd = existingVoiceoverStart + voiceover.durationInSeconds;

                if(newVoiceoverStart > existingVoiceoverEnd || newVoiceoverEnd < existingVoiceoverStart)
                    continue; // No overlap

                overlappingVoiceovers.Add(voiceover.streamId);
            }

            return overlappingVoiceovers;
        }

        public static Annotation TryGetBranchingRecordingThatStartsAtTimestamp(Metadata metadata, float timestamp) {
            if(metadata?.BranchingRecordings == null || metadata.BranchingRecordings.Count == 0)
                return null;

            return metadata.BranchingRecordings.Find(branchingRecording => Math.Abs(branchingRecording.timestamp - timestamp) < epsilon);
        }

        public static bool TimestampWithinAnyVoiceover(Metadata metadata, float timestamp) {
            return TryGetVoiceoverForTimestamp(metadata, timestamp) != null;
        }

        public static Annotation TryGetVoiceoverForTimestamp(Metadata metadata, float timestamp) {
            if(metadata?.Voiceovers == null || metadata.Voiceovers.Count == 0)
                return null;

            foreach(var voiceover in metadata.Voiceovers) {
                var start = voiceover.timestamp;
                var end = start + voiceover.durationInSeconds;
                if(timestamp >= start && timestamp <= end) {
                    return voiceover;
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

            foreach(var voiceover in metadata.Voiceovers) {
                timestamps.Add(voiceover.timestamp);
            }

            foreach(var branchingRecording in metadata.BranchingRecordings) {
                timestamps.Add(branchingRecording.timestamp);
            }

            foreach(var bookmark in metadata.bookmarks) {
                timestamps.Add(bookmark.timestamp);
            }

            timestamps.Sort();
            return timestamps;
        }

        public static bool TryFindAnnotationTimestamp(Metadata metadata, float currentTimestamp, bool searchForward, out float annotationTimestamp) {
            return TryFindAnnotationTimestamp(metadata, currentTimestamp, searchForward, true, out annotationTimestamp);
        }

        public static bool TryFindAnnotationTimestamp(Metadata metadata, float currentTimestamp, bool searchForward, bool excludeCurrent, out float annotationTimestamp) {
            annotationTimestamp = -1;
            var timestamps = GetAnnotationTimestamps(metadata);

            if(searchForward) {
                if(timestamps != null && timestamps.Count > 0) {
                    var index = excludeCurrent
                        ? AlgorithmUtils.UpperBound(timestamps, currentTimestamp)
                        : AlgorithmUtils.LowerBound(timestamps, currentTimestamp);
                    if(index < timestamps.Count) {
                        annotationTimestamp = timestamps[index];
                        return true;
                    }
                }
                // Fall back to clip end as a navigation target
                var clipEnd = GetEffectiveClipLength(metadata);
                if(currentTimestamp < clipEnd) {
                    annotationTimestamp = clipEnd;
                    return true;
                }
            }
            else {
                if(timestamps != null && timestamps.Count > 0) {
                    var index = AlgorithmUtils.LowerBound(timestamps, currentTimestamp);
                    if(index > 0) {
                        annotationTimestamp = timestamps[index - 1];
                        return true;
                    }
                }
                // Fall back to clip start as a navigation target
                if(currentTimestamp > metadata.firstFrameTimestamp) {
                    annotationTimestamp = metadata.firstFrameTimestamp;
                    return true;
                }
            }

            return false;
        }
    }
}