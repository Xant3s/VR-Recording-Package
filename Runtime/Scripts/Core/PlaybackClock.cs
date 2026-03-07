using UnityEngine;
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
        public int frameIndexBeforeSeek;
        public bool seekedToEnd;
    }

    public class PlaybackClock {
        public int CurrentFrameIndex { get; private set; }
        public int LastFrameIndex => metadata == null ? 0 : metadata.totalFrameCount - 1;
        public float ReplayTimeInSeconds { get; private set; }
        public float NormalizedReplayTime { get; private set; }
        public float ClipLengthInSeconds { get; private set; }
        public bool IsLooping { get; set; }

        private Metadata metadata;

        
        public void SetMetadata(Metadata data) {
            metadata = data;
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

            if(CurrentFrameIndex < metadata.totalFrameCount) {
                ReplayTimeInSeconds = MetadataUtils.GetTimestampForIndex(metadata, CurrentFrameIndex);
                NormalizedReplayTime = ClipLengthInSeconds > 0 ? ReplayTimeInSeconds / ClipLengthInSeconds : 0;
                CurrentFrameIndex++;
                return FrameAdvanceResult.Normal;
            }

            if(IsLooping) {
                return FrameAdvanceResult.Looped;
            }

            if(ReplayTimeInSeconds >= ClipLengthInSeconds) {
                return FrameAdvanceResult.Finished;
            }

            // Still within effective clip length (e.g., commentary extends past original frames)
            var frameDuration = 1f / metadata.framesPerSecond;
            ReplayTimeInSeconds += frameDuration;
            NormalizedReplayTime = ClipLengthInSeconds > 0 ? ReplayTimeInSeconds / ClipLengthInSeconds : 0;
            return FrameAdvanceResult.HoldLastFrame;
        }

        public SeekResult Seek(float normalizedTargetTime) {
            var result = new SeekResult();
            if(metadata == null) return result;

            result.frameIndexBeforeSeek = CurrentFrameIndex;

            var targetTime = normalizedTargetTime * ClipLengthInSeconds;
            var targetFrame = Mathf.Clamp((int)(targetTime * metadata.framesPerSecond), 0, metadata.totalFrameCount - 1);

            if(targetFrame == CurrentFrameIndex) {
                return result;
            }

            result.changed = true;
            CurrentFrameIndex = targetFrame;
            ReplayTimeInSeconds = CurrentFrameIndex / (float)metadata.framesPerSecond;
            NormalizedReplayTime = ClipLengthInSeconds > 0 ? ReplayTimeInSeconds / ClipLengthInSeconds : 0;
            result.seekedToEnd = CurrentFrameIndex >= metadata.totalFrameCount - 1;

            // Advance past the seek target so the next AdvanceFrame starts from the following frame.
            // Callers that need the seek target frame index should use (CurrentFrameIndex - 1).
            CurrentFrameIndex++;

            return result;
        }

        public bool IsClipFinished() {
            if(metadata == null) return false;
            return CurrentFrameIndex >= metadata.totalFrameCount;
        }

        public void ToggleIsLooping() => IsLooping = !IsLooping;
    }
}
