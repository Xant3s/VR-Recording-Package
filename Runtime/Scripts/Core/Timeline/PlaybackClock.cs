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
        public float ClipLengthInSeconds => MetadataUtils.GetEffectiveClipLength(metadata);
        public bool IsLooping { get; private set; }
        public bool IsFinished => metadata != null && CurrentFrameIndex >= metadata.totalFrameCount;

        private Metadata metadata;

        public void SetMetadata(Metadata data) {
            metadata = data;
            Reset();
        }

        public void Reset() {
            CurrentFrameIndex = 0;
            UpdateDerivedProperties();
        }

        public FrameAdvanceResult AdvanceFrame() {
            if(metadata == null) return FrameAdvanceResult.Stalled;

            if(CurrentFrameIndex < metadata.totalFrameCount) {
                UpdateDerivedProperties();
                CurrentFrameIndex++;
                return FrameAdvanceResult.Normal;
            }

            if(IsLooping) {
                return FrameAdvanceResult.Looped;
            }

            var frameDuration = 1f / metadata.framesPerSecond;

            if(ReplayTimeInSeconds >= ClipLengthInSeconds - frameDuration * 0.5f) {
                ReplayTimeInSeconds = ClipLengthInSeconds;
                UpdateNormalizedReplayTime();
                return FrameAdvanceResult.Finished;
            }

            // Still within effective clip length (e.g., voiceover extends past original frames)
            ReplayTimeInSeconds += frameDuration;
            UpdateNormalizedReplayTime();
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
            UpdateDerivedProperties();

            // When seeking past the last frame (e.g., voiceovers extend the effective clip length),
            // use the actual target time instead of the frame-derived time.
            if(targetTime > ReplayTimeInSeconds)
                ReplayTimeInSeconds = Mathf.Min(targetTime, ClipLengthInSeconds);
            UpdateNormalizedReplayTime();

            result.seekedToEnd = CurrentFrameIndex >= metadata.totalFrameCount - 1;

            // Advance past the seek target so the next AdvanceFrame starts from the following frame.
            CurrentFrameIndex++;

            return result;
        }

        private void UpdateDerivedProperties() {
            if(metadata == null) return;
            ReplayTimeInSeconds = MetadataUtils.GetTimestampForIndex(metadata, CurrentFrameIndex);
            UpdateNormalizedReplayTime();
        }

        private void UpdateNormalizedReplayTime() {
            NormalizedReplayTime = ClipLengthInSeconds > 0 ? ReplayTimeInSeconds / ClipLengthInSeconds : 0;
        }

        public void ToggleIsLooping() => IsLooping = !IsLooping;
    }
}
