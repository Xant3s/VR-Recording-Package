using System;
using System.Collections.Generic;

namespace VRRecorder.AudioRecording {
    /// <summary>
    /// Pure logic for audio playback timing decisions.
    /// </summary>
    public class AudioPlaybackScheduler {
        public enum ActionType {
            None,
            Play,
            Defer,
            Stop
        }

        public readonly struct Decision {
            public readonly ActionType action;
            public readonly string streamId;
            public readonly float duration;
            public readonly float seekTime;
            public readonly int sampleRate;

            private Decision(ActionType action, string streamId = null, float duration = 0, float seekTime = 0, int sampleRate = 0) {
                this.action = action;
                this.streamId = streamId;
                this.duration = duration;
                this.seekTime = seekTime;
                this.sampleRate = sampleRate;
            }

            public static Decision None() => new(ActionType.None);
            public static Decision Stop() => new(ActionType.Stop);
            public static Decision Defer() => new(ActionType.Defer);
            public static Decision Play(string streamId, float duration, float seekTime, int sampleRate) =>
                new(ActionType.Play, streamId, duration, seekTime, sampleRate);
        }

        public struct AudioRecordingInfo {
            public string streamId;
            public float timestamp;
            public float durationInSeconds;
            public int sampleRate;

            public float EndTime => timestamp + durationInSeconds;
        }

        private AudioRecordingInfo? pendingStart;
        public bool HasPendingStart => pendingStart.HasValue;
        public AudioRecordingInfo? PendingRecording => pendingStart;

        public void Reset() {
            pendingStart = null;
        }

        /// <summary>
        /// Decide what to do when replay starts (called once at play start).
        /// </summary>
        public Decision EvaluateStartReplay(float replayTime, IReadOnlyList<AudioRecordingInfo> recordings) {
            pendingStart = null;

            if(recordings == null || recordings.Count == 0) {
                return Decision.None();
            }

            var target = FindRecordingAt(replayTime, recordings);
            if(target.HasValue) {
                var rec = target.Value;
                return Decision.Play(rec.streamId, rec.durationInSeconds, replayTime - rec.timestamp, rec.sampleRate);
            }

            // Check if we're before the first recording's end
            var first = recordings[0];
            if(replayTime < first.EndTime) {
                pendingStart = first;
                return Decision.Defer();
            }

            return Decision.None();
        }

        /// <summary>
        /// Called each frame during playback. Checks if a deferred audio should now start.
        /// </summary>
        public Decision EvaluateFrame(float replayTime) {
            if(!pendingStart.HasValue) {
                return Decision.None();
            }

            var rec = pendingStart.Value;
            if(replayTime < rec.timestamp) {
                return Decision.None();
            }

            pendingStart = null;
            var seekTime = replayTime - rec.timestamp;
            return Decision.Play(rec.streamId, rec.durationInSeconds, seekTime, rec.sampleRate);
        }

        /// <summary>
        /// Decide what to do when jumping/seeking to a specific time.
        /// </summary>
        public Decision EvaluateJump(float timeInSeconds, IReadOnlyList<AudioRecordingInfo> recordings) {
            pendingStart = null;

            if(recordings == null || recordings.Count == 0) {
                return Decision.Stop();
            }

            var target = FindRecordingAt(timeInSeconds, recordings);
            if(target.HasValue) {
                var rec = target.Value;
                return Decision.Play(rec.streamId, rec.durationInSeconds, timeInSeconds - rec.timestamp, rec.sampleRate);
            }

            // Check if we're before the first recording's start but within its span
            if(recordings.Count > 0) {
                var first = recordings[0];
                if(timeInSeconds < first.EndTime) {
                    pendingStart = first;
                    return Decision.Defer();
                }
            }

            return Decision.Stop();
        }

        /// <summary>
        /// Compute the correct clip duration for a given audio stream duration and seek time.
        /// </summary>
        public static float ComputeClipDuration(float streamDuration, float seekTime) {
            return Math.Max(0f, streamDuration - seekTime);
        }

        private static AudioRecordingInfo? FindRecordingAt(float time, IReadOnlyList<AudioRecordingInfo> recordings) {
            for(var i = 0; i < recordings.Count; i++) {
                var rec = recordings[i];
                if(time >= rec.timestamp && time < rec.EndTime) {
                    return rec;
                }
            }
            return null;
        }
    }
}
