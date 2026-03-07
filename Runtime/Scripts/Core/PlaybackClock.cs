using UnityEngine;
using VRRecorder.Binary;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    public enum FrameAdvanceResult {
        Normal,
        HoldLastFrame,
        Looped,
        Finished,
        Stalled
    }

    public struct SeekResult {
        public bool changed;
        public int frameIndexBeforeJumping;
        public bool jumpedToEnd;
    }

    public class PlaybackClock {
        public int CurrentFrameIndex { get; private set; }
        public float ReplayTimeInSeconds { get; private set; }
        public float NormalizedReplayTime { get; private set; }
        public float ClipLengthInSeconds { get; private set; }
        public bool IsLooping { get; set; }

        private Metadata metadata;
        private StreamingRecordingReader reader;

        public void SetMetadata(Metadata data, StreamingRecordingReader newReader) {
            metadata = data;
            reader = newReader;
            ClipLengthInSeconds = MetadataUtils.GetEffectiveClipLength(data);
            Reset();
        }

        public void Reset() {
            CurrentFrameIndex = 0;
            ReplayTimeInSeconds = 0;
            NormalizedReplayTime = 0;
        }

        public FrameAdvanceResult AdvanceFrame() {
            if(metadata == null) return FrameAdvanceResult.Stalled;

            var isWithinOriginalFrames = CurrentFrameIndex < metadata.totalFrameCount;

            if(isWithinOriginalFrames) {
                ReplayTimeInSeconds = MetadataUtils.GetTimestampForIndex(metadata, CurrentFrameIndex);
                NormalizedReplayTime = ReplayTimeInSeconds / ClipLengthInSeconds;
                reader?.SetPlaybackPosition(ReplayTimeInSeconds);
                CurrentFrameIndex++;
                return FrameAdvanceResult.Normal;
            }

            // Beyond original frames
            if(IsLooping) {
                return FrameAdvanceResult.Looped;
            }

            var isBeyondEffectiveClipLength = ReplayTimeInSeconds >= ClipLengthInSeconds;
            if(isBeyondEffectiveClipLength) {
                return FrameAdvanceResult.Finished;
            }

            // Still within effective clip length (e.g. commentary extends past original frames)
            var frameDuration = 1f / metadata.framesPerSecond;
            ReplayTimeInSeconds += frameDuration;
            NormalizedReplayTime = ReplayTimeInSeconds / ClipLengthInSeconds;
            return FrameAdvanceResult.HoldLastFrame;
        }

        public int GetLastFrameIndex() {
            if(metadata == null) return 0;
            return metadata.totalFrameCount - 1;
        }

        public SeekResult Seek(float normalizedTargetTime) {
            var result = new SeekResult();
            if(metadata == null) return result;

            result.frameIndexBeforeJumping = CurrentFrameIndex;

            var targetTime = normalizedTargetTime * ClipLengthInSeconds;
            CurrentFrameIndex =
                Mathf.Clamp((int)(targetTime * metadata.framesPerSecond), 0, metadata.totalFrameCount - 1);

            if(CurrentFrameIndex == result.frameIndexBeforeJumping) {
                return result;
            }

            result.changed = true;

            ReplayTimeInSeconds = reader?.GetFrame(CurrentFrameIndex)?.timestamp ??
                                  CurrentFrameIndex / (float)metadata.framesPerSecond;
            NormalizedReplayTime = ReplayTimeInSeconds / ClipLengthInSeconds;
            reader?.SetPlaybackPosition(ReplayTimeInSeconds);

            result.jumpedToEnd = CurrentFrameIndex >= metadata.totalFrameCount - 1;
            CurrentFrameIndex++;

            return result;
        }

        public float GetCurrentTimestamp() {
            if(metadata == null) return 0;
            var clampedFrameIndex = Mathf.Clamp(CurrentFrameIndex - 1, 0, metadata.totalFrameCount - 1);
            return reader?.GetFrame(clampedFrameIndex)?.timestamp ??
                   clampedFrameIndex / (float)metadata.framesPerSecond;
        }

        public bool IsClipFinished() {
            if(metadata == null) return false;
            return CurrentFrameIndex >= metadata.totalFrameCount;
        }

        public void ToggleIsLooping() => IsLooping = !IsLooping;
    }
}
